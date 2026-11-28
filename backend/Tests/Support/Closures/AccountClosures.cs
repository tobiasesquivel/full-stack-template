using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Features.Users.ScheduleAccountClosure;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Rows;
using Wolverine;
using Xunit;

namespace TemplateApp.Tests.Support.Closures;

internal static class AccountClosures
{
    public static Dictionary<string, string> GracePeriod(int seconds, int firstReminder, int secondReminder) => new()
    {
        ["AccountClosure:GracePeriodSeconds"] = seconds.ToString(CultureInfo.InvariantCulture),
        ["AccountClosure:ReminderOffsetsSeconds:0"] = firstReminder.ToString(CultureInfo.InvariantCulture),
        ["AccountClosure:ReminderOffsetsSeconds:1"] = secondReminder.ToString(CultureInfo.InvariantCulture),
    };

    public static async Task<JsonElement> ClosureAsync(TestSession session, Guid closureId)
    {
        SessionResponse response = await session.SendAsync(HttpMethod.Get, $"api/v1/users/closures/{closureId}", csrf: false);
        Assert.Equal(HttpStatusCode.OK, response.Status);
        Assert.NotNull(response.Payload);
        using (response.Payload)
            return response.Payload.RootElement.Clone();
    }

    public static Task<string?> SagaStateAsync(IsolatedApi api, Guid closureId) =>
        api.Pair.Monolith.Services.TextAsync($"""SELECT "State" AS "Value" FROM users."AccountClosureSagas" WHERE "ClosureId" = {closureId}""");

    public static Task<string?> DecisionAsync(IsolatedApi api, Guid closureId) =>
        api.Pair.Monolith.Services.TextAsync($"""SELECT "Outcome" AS "Value" FROM auth."AccountClosures" WHERE "ClosureId" = {closureId}""");

    public static async Task EndGracePeriodAsync(IsolatedApi api, Guid closureId)
    {
        using IServiceScope scope = api.Pair.Monolith.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>()
            .InvokeAsync(new AccountClosureGraceExpired(closureId, TimeSpan.Zero), TestContext.Current.CancellationToken);
    }

    public static async Task<string[]> HistoryAsync(IsolatedApi api, Guid closureId)
    {
        string? rows = await api.Pair.Monolith.Services.TextAsync(
            $"""
            SELECT string_agg(CASE WHEN "Kind" = 'reminder-sent' THEN "Kind" || ':' || "Detail" ELSE "Kind" END, ',' ORDER BY "Id") AS "Value"
            FROM users."AccountClosureHistory" WHERE "ClosureId" = {closureId}
            """);
        return rows is null ? [] : rows.Split(',');
    }

    public static Task<long> GracePeriodsAsync(IsolatedApi api, Guid closureId) =>
        api.Pair.Monolith.Services.CountAsync($"""SELECT count(*) AS "Value" FROM users."AccountClosureGracePeriods" WHERE "ClosureId" = {closureId}""");

    public static Task<long> ScheduledTimersAsync(IsolatedApi api) =>
        api.Pair.Monolith.Services.CountAsync(
            $"""
            SELECT count(*) AS "Value" FROM wolverine.wolverine_incoming_envelopes
            WHERE status IN ('Scheduled', 'Incoming') AND (message_type LIKE '%AccountClosureReminderDue%' OR message_type LIKE '%AccountClosureGraceExpired%')
            """);

    public static Task<SessionResponse> CancelAsync(TestSession session, Guid closureId) =>
        session.SendAsync(HttpMethod.Post, $"api/v1/users/closures/{closureId}/cancel");

    public static async Task<(SessionResponse Response, Guid ClosureId, DateTimeOffset ClosesAt)> ScheduleClosureAsync(TestSession session, string route)
    {
        SessionResponse accepted = await session.SendAsync(HttpMethod.Delete, route);
        Assert.Equal(HttpStatusCode.Accepted, accepted.Status);
        Assert.NotNull(accepted.Payload);
        using (accepted.Payload)
        {
            JsonElement body = accepted.Payload.RootElement;
            Assert.Equal("scheduled", body.GetProperty("status").GetString());
            return (accepted, body.GetProperty("closureId").GetGuid(), body.GetProperty("closesAt").GetDateTimeOffset());
        }
    }

    public static async Task<(SessionResponse Response, Guid ClosureId)> RequestClosureAsync(IsolatedApi api, TestSession session, string route)
    {
        (SessionResponse accepted, Guid closureId, _) = await AccountClosures.ScheduleClosureAsync(session, route);
        await EndGracePeriodAsync(api, closureId);
        return (accepted, closureId);
    }

    public static async Task<JsonElement> MeAsync(TestSession session, string route)
    {
        SessionResponse me = await session.SendAsync(HttpMethod.Get, route, csrf: false);
        Assert.Equal(HttpStatusCode.OK, me.Status);
        Assert.NotNull(me.Payload);
        using (me.Payload)
            return me.Payload.RootElement.Clone();
    }
}

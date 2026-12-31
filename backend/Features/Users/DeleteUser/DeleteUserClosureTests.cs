using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TemplateApp.Tests.Support.Closures;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Probes;
using TemplateApp.Tests.Support.Rows;
using Xunit;

namespace TemplateApp.Features.Users.DeleteUser;

public sealed class DeleteUserClosureTests : IDisposable
{
    private readonly string _server;
    private readonly List<IsolatedApi> _apis = [];

    public DeleteUserClosureTests(PostgresFixture postgres)
    {
        _server = postgres.ConnectionString;
    }

    [Fact]
    public async Task TheLastSuperAdminAsksToClose_AuthRejects_AndTheAccountStaysWhole()
    {
        CapturedLogs logs = new();
        IsolatedApi api = await StartAsync(services => services.AddSingleton<ILoggerFactory>(new LoggerFactory([logs])));
        using RecordedMeasurements finished = new(api.Services, "TemplateApp.Users", "templateapp.account_closures.finished");
        TestSession alice = await api.SignUpAsync("alice");
        await api.Services.SetRoleAsync(alice.UserName, "SuperAdmin", member: true);
        await alice.CreateTaskAsync("Primera");
        await alice.CreateTaskAsync("Segunda");
        await alice.CreateProjectAsync("Mudanza");
        await api.DrainAsync();

        (_, Guid closure) = await AccountClosures.RequestClosureAsync(api, alice, "api/v1/users/me");
        await alice.CreateTaskAsync("Durante el cierre");
        JsonElement closing = await AccountClosures.MeAsync(alice, "api/v1/users/me");
        await api.DrainAsync();

        Assert.Equal("closing", closing.GetProperty("accountStatus").GetString());
        JsonElement me = await AccountClosures.MeAsync(alice, "api/v1/users/me");
        Assert.Equal("active", me.GetProperty("accountStatus").GetString());
        JsonElement last = me.GetProperty("lastClosure");
        Assert.Equal((closure, "rejected", "Auth.LastSuperAdmin"), (last.GetProperty("closureId").GetGuid(), last.GetProperty("outcome").GetString(), last.GetProperty("reason").GetString()));
        Assert.Equal(new Dictionary<string, long> { ["auth.AspNetUsers"] = 1, ["auth.AspNetUserRoles"] = 2, ["auth.Sessions"] = 1, ["users.UserProfiles"] = 1, ["tasks.TaskItems"] = 3, ["projects.Projects"] = 1 }, (await api.Services.OwnedRowsAsync(alice.AuthId)).NonZero);
        Assert.Equal("Rejected", await AccountClosures.DecisionAsync(api, closure));
        await alice.CreateTaskAsync("Después del rechazo");
        Assert.Equal(["rejected"], finished.Values.Select(v => (string)v.Tags["templateapp.account_closure.outcome"]!));
        string[] steps = logs.Entries
            .Where(entry => entry.Message.Contains(closure.ToString(), StringComparison.Ordinal))
            .Select(entry => entry.Category[(entry.Category.LastIndexOf('.') + 1)..])
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["AccountClosureGracePeriod", "AccountClosureSaga", "CancelAccountClosure", "DecideAccountClosure", "DeleteUserCommand", "StartAccountClosure"], steps.Order(StringComparer.Ordinal));
        Assert.Equal("Rejected", await AccountClosures.SagaStateAsync(api, closure));
    }

    [Fact]
    public async Task AnOrdinaryUserAsksToClose_TheClosureCompletes_AndNoRowOfTheAccountStays()
    {
        IsolatedApi api = await StartAsync();
        using RecordedMeasurements finished = new(api.Services, "TemplateApp.Users", "templateapp.account_closures.finished");
        TestSession bob = await api.SignUpAsync("bob");
        await bob.CreateTaskAsync("Sin clave");
        await bob.CreateProjectAsync("Mudanza");
        SessionResponse keyed = await bob.SendAsync(
            HttpMethod.Post,
            "api/v1/tasks",
            new { title = "Con clave" },
            headers: new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString() });
        keyed.Payload?.Dispose();
        Assert.Equal(HttpStatusCode.Created, keyed.Status);
        Assert.Equal(new Dictionary<string, long> { ["auth.AspNetUsers"] = 1, ["auth.AspNetUserRoles"] = 1, ["auth.Sessions"] = 1, ["users.UserProfiles"] = 1, ["tasks.TaskItems"] = 2, ["projects.Projects"] = 1, ["platform.IdempotencyKeys"] = 1 }, (await api.Services.OwnedRowsAsync(bob.AuthId)).NonZero);

        (_, Guid closure) = await AccountClosures.RequestClosureAsync(api, bob, "api/v1/users/me");
        await api.DrainAsync();

        SessionResponse denied = await bob.SendAsync(HttpMethod.Get, "api/v1/users/me", csrf: false);
        denied.Payload?.Dispose();
        Assert.Equal(HttpStatusCode.Unauthorized, denied.Status);
        Assert.Empty((await api.Services.OwnedRowsAsync(bob.AuthId)).NonZero);
        Assert.Equal(1, await api.Services.CountAsync($"""SELECT count(*) AS "Value" FROM tasks."DeletedOwners" WHERE "OwnerId" = {bob.AuthId}"""));
        Assert.Equal("Completed", await AccountClosures.DecisionAsync(api, closure));
        Assert.Equal("Completed", await AccountClosures.SagaStateAsync(api, closure));
        Assert.Equal(1, await api.Services.CountAsync(
            $"""SELECT count(*) AS "Value" FROM users."OutboxMessages" WHERE "Type" = 'users.user-deleted' AND "Payload"->>'authId' = {bob.AuthId}"""));
        Assert.Equal(["completed"], finished.Values.Select(v => (string)v.Tags["templateapp.account_closure.outcome"]!));
        AuditRow profileDeletion = (await api.Services.AuditEntriesAsync(bob.AuthId)).Last();
        Assert.Equal(("Deleted", "system", null), (profileDeletion.Operation, profileDeletion.ActorKind, profileDeletion.ActorId));
        await bob.CsrfAsync();
        SessionResponse relogin = await bob.SendAsync(HttpMethod.Post, "api/v1/auth/login", new { userName = bob.UserName, password = bob.Password });
        relogin.Payload?.Dispose();
        Assert.Equal(HttpStatusCode.Unauthorized, relogin.Status);
    }

    public void Dispose()
    {
        foreach (IsolatedApi api in _apis)
            api.Dispose();
    }

    private async Task<IsolatedApi> StartAsync(Action<IServiceCollection>? configure = null)
    {
        IsolatedApi api = await IsolatedApi.StartAsync(_server, configure);
        _apis.Add(api);
        return api;
    }
}

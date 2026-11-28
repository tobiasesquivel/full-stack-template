using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Features.Auth.Persistence;
using TemplateApp.Features.Tasks.Persistence;
using TemplateApp.Features.Users.DeleteUser;
using TemplateApp.Features.Users.Persistence;
using TemplateApp.Tests.Messaging;
using TemplateApp.Tests.Support.Closures;
using TemplateApp.Tests.Support;
using TemplateApp.Tests.Support.Bus;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Probes;
using TemplateApp.Tests.Support.Rows;
using Xunit;

namespace TemplateApp.Features.Users.OrchestrateAccountClosure;

public sealed class AccountClosureUpgradeTests : IAsyncDisposable
{
    private const string LastMigrationBeforeParticipants = "20261120165458_ProtectAccountClosureHistory";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);

    private readonly string _server;
    private readonly RabbitMqFixture _rabbit;
    private readonly List<IsolatedApi> _apis = [];
    private readonly List<TaskEventsBroker> _brokers = [];

    public AccountClosureUpgradeTests(PostgresFixture postgres, RabbitMqFixture rabbit)
    {
        _server = postgres.ConnectionString;
        _rabbit = rabbit;
    }

    [Fact]
    public async Task AClosureTheEarlierVersionSavedWhileHoldingTasks_CompletesAfterTheUpgradeAndARestart()
    {
        IsolatedApi before = await StartAsync();
        TaskEventsBroker broker = await ConnectAsync(before);
        TestSession bob = await before.SignUpAsync("bob");
        await bob.CreateTaskAsync("Embalar");
        await bob.CreateProjectAsync("Mudanza");
        await before.DrainAsync();
        await MonolithListener.StopAsync(before, MonolithListener.Closures);

        (_, Guid closure) = await AccountClosures.RequestClosureAsync(before, bob, "api/v1/users/me");
        Assert.Equal(1, await Eventually.Async(() => DeleteUserBrokerTests.HoldsAsync(before, bob.AuthId), holds => holds == 1, Wait));
        await before.PublishOutboxAsync<TasksDbContext>();
        Assert.Equal(1u, await Eventually.Async(() => broker.CountAsync(MonolithListener.Closures), waiting => waiting == 1, Wait));
        await broker.PurgeAsync(MonolithListener.Closures);
        await broker.BindLegacyAsync("tasks.task-events", "tasks.owner-tasks-held", MonolithListener.Closures);
        await broker.PublishAsync("tasks.owner-tasks-held", Guid.NewGuid(), new { closureId = closure, userId = bob.AuthId, heldAt = DateTimeOffset.UtcNow });
        string? saved = await DowngradeAsync(before, closure);
        before.Dispose();

        IsolatedApi after = Restart(before);
        using RecordedMeasurements finished = new(after.Pair.Monolith.Services, "TemplateApp.Users", "templateapp.account_closures.finished");
        await after.DrainAsync();

        Assert.Equal("HoldingTasks", saved);
        Assert.Equal("Completed", await AccountClosures.SagaStateAsync(after, closure));
        Assert.Equal("Completed", await AccountClosures.DecisionAsync(after, closure));
        Assert.Equal(2, await TasksRepliesAsync(after, "tasks.owner-tasks-held", closure));
        Assert.Equal("Tasks", await ParticipantsAsync(after, closure));
        Assert.Empty((await after.Pair.OwnedRowsAsync(bob.AuthId)).NonZero);
        Assert.Equal(["completed"], finished.Values.Select(v => (string)v.Tags["templateapp.account_closure.outcome"]!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AClosureTheEarlierVersionSavedWhileReleasingTasks_IsRejectedAfterTheUpgradeAndARestart(bool tasksAlreadyReleased)
    {
        IsolatedApi before = await StartAsync();
        TaskEventsBroker broker = await ConnectAsync(before);
        TestSession alice = await before.SignUpAsync("alice");
        await before.Pair.Monolith.Services.SetRoleAsync(alice.UserName, "SuperAdmin", member: true);
        await alice.CreateTaskAsync("Sigue");

        (_, Guid closure) = await AccountClosures.RequestClosureAsync(before, alice, "api/v1/users/me");
        Assert.Equal(1, await Eventually.Async(() => DeleteUserBrokerTests.HoldsAsync(before, alice.AuthId), holds => holds == 1, Wait));
        await TasksListener.StopAsync(before);
        await before.PublishOutboxAsync<TasksDbContext>();
        Assert.Equal("Rejected", await Eventually.Async(() => AccountClosures.DecisionAsync(before, closure), decision => decision == "Rejected", Wait));
        await before.PublishOutboxAsync<AuthDbContext>();
        Assert.Equal("Releasing", await Eventually.Async(() => AccountClosures.SagaStateAsync(before, closure), state => state == "Releasing", Wait));
        Assert.Equal(1u, await Eventually.Async(() => broker.CountAsync("tasks.account-closures"), waiting => waiting == 1, Wait));
        await broker.PurgeAsync("tasks.account-closures");
        if (tasksAlreadyReleased)
        {
            using (IServiceScope scope = before.Pair.Tasks.Services.CreateScope())
                Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<TasksDbContext>().OwnerHolds.Where(h => h.OwnerId == alice.AuthId).ExecuteDeleteAsync(TestContext.Current.CancellationToken));
            await broker.BindLegacyAsync("tasks.task-events", "tasks.owner-tasks-released", MonolithListener.Closures);
            await broker.PublishAsync("tasks.owner-tasks-released", Guid.NewGuid(), new { closureId = closure, userId = alice.AuthId, releasedAt = DateTimeOffset.UtcNow });
        }
        else
        {
            await broker.BindLegacyAsync("tasks.commands", "tasks.release-owner-tasks", "tasks.account-closures");
            await broker.PublishAsync("tasks.commands", "tasks.release-owner-tasks", Guid.NewGuid(), new { closureId = closure, userId = alice.AuthId });
        }

        string? saved = await DowngradeAsync(before, closure);
        before.Dispose();

        IsolatedApi after = Restart(before);
        await after.DrainAsync();

        Assert.Equal("ReleasingTasks", saved);
        Assert.Equal("Rejected", await AccountClosures.SagaStateAsync(after, closure));
        Assert.Equal(0, await DeleteUserBrokerTests.HoldsAsync(after, alice.AuthId));
        TestSession again = alice.CopyTo(after.Pair.CreateClient());
        JsonElement me = await AccountClosures.MeAsync(again, "api/v1/users/me");
        JsonElement last = me.GetProperty("lastClosure");
        Assert.Equal(("active", "rejected", "Auth.LastSuperAdmin"), (me.GetProperty("accountStatus").GetString(), last.GetProperty("outcome").GetString(), last.GetProperty("reason").GetString()));
        await again.CreateTaskAsync("Después de actualizar");
    }

    public async ValueTask DisposeAsync()
    {
        foreach (TaskEventsBroker broker in _brokers)
            await broker.DisposeAsync();
        foreach (IsolatedApi api in _apis)
            api.Dispose();
    }

    private static async Task<string?> DowngradeAsync(IsolatedApi api, Guid closureId)
    {
        using (IServiceScope scope = api.Pair.Monolith.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<UsersDbContext>().GetService<IMigrator>().MigrateAsync(LastMigrationBeforeParticipants, TestContext.Current.CancellationToken);

        return await AccountClosures.SagaStateAsync(api, closureId);
    }

    private static Task<long> TasksRepliesAsync(IsolatedApi api, string type, Guid closureId) =>
        api.Pair.Monolith.Services.CountAsync(
            $"""SELECT count(*) AS "Value" FROM tasks."OutboxMessages" WHERE "Type" = {type} AND "Payload"->>'closureId' = {closureId.ToString()}""");

    private static Task<string?> ParticipantsAsync(IsolatedApi api, Guid closureId) =>
        api.Pair.Monolith.Services.TextAsync(
            $"""SELECT array_to_string("Participants", ',') AS "Value" FROM users."AccountClosureSagas" WHERE "ClosureId" = {closureId}""");

    private async Task<IsolatedApi> StartAsync()
    {
        IsolatedApi api = await IsolatedApi.StartAsync(_server, _rabbit.Uri);
        _apis.Add(api);
        return api;
    }

    private IsolatedApi Restart(IsolatedApi before)
    {
        IsolatedApi api = IsolatedApi.StartOn(before.Database, _rabbit.Uri, before.Prefix);
        _apis.Add(api);
        return api;
    }

    private async Task<TaskEventsBroker> ConnectAsync(IsolatedApi api)
    {
        TaskEventsBroker broker = await TaskEventsBroker.ConnectAsync(_rabbit, api.Prefix);
        _brokers.Add(broker);
        return broker;
    }
}

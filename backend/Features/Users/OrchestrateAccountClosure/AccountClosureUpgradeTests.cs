using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TemplateApp.Features.Auth.Persistence;
using TemplateApp.Features.Users.Persistence;
using TemplateApp.Tests.Support;
using TemplateApp.Tests.Support.Bus;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Closures;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Rows;
using Xunit;

namespace TemplateApp.Features.Users.OrchestrateAccountClosure;

public sealed class AccountClosureUpgradeTests : IDisposable
{
    private const string LastMigrationBeforeParticipants = "20261120165458_ProtectAccountClosureHistory";

    private readonly string _server;
    private readonly RemoteParticipantProbe _probe = new();
    private readonly List<IsolatedApi> _apis = [];

    public AccountClosureUpgradeTests(PostgresFixture postgres)
    {
        _server = postgres.ConnectionString;
    }

    [Fact]
    public async Task AClosureTheEarlierVersionSavedWhileHoldingTasks_CompletesAfterTheUpgradeAndARestart()
    {
        IsolatedApi before = await StartAsync();
        TestSession bob = await before.SignUpAsync("bob");
        await bob.CreateTaskAsync("Embalar");
        await bob.CreateProjectAsync("Mudanza");
        await before.DrainAsync();
        (_, Guid closure) = await AccountClosures.RequestClosureAsync(before, bob, "api/v1/users/me");
        await _probe.NextAsync(before);
        string? saved = await DowngradeAsync(before, closure);
        before.Dispose();

        IsolatedApi after = Restart(before);
        await after.DrainAsync();

        Assert.Equal("HoldingTasks", saved);
        Assert.Equal("Completed", await AccountClosures.SagaStateAsync(after, closure));
        Assert.Equal("Completed", await AccountClosures.DecisionAsync(after, closure));
        Assert.Empty((await after.Services.OwnedRowsAsync(bob.AuthId)).NonZero);
    }

    [Fact]
    public async Task AClosureTheEarlierVersionSavedWhileReleasingTasks_IsRejectedAfterTheUpgradeAndARestart()
    {
        IsolatedApi before = await StartAsync();
        TestSession alice = await before.SignUpAsync("alice");
        await before.Services.SetRoleAsync(alice.UserName, "SuperAdmin", member: true);
        await alice.CreateTaskAsync("Sigue");
        (_, Guid closure) = await AccountClosures.RequestClosureAsync(before, alice, "api/v1/users/me");
        ParticipantCommand hold = await _probe.NextAsync(before);
        await before.PublishAsync(Guid.NewGuid(), new OwnerDataHeldIntegrationEvent(closure, alice.AuthId, RemoteParticipantProbe.Name, hold.Attempt, DateTimeOffset.UtcNow));
        await _probe.NextAsync(before);
        string? saved = await DowngradeAsync(before, closure);
        before.Dispose();

        IsolatedApi after = Restart(before);
        await after.DrainAsync();

        Assert.Equal("ReleasingTasks", saved);
        Assert.Equal("Rejected", await AccountClosures.SagaStateAsync(after, closure));
        TestSession again = alice.CopyTo(after.CreateClient());
        JsonElement me = await AccountClosures.MeAsync(again, "api/v1/users/me");
        JsonElement last = me.GetProperty("lastClosure");
        Assert.Equal(("active", "rejected", "Auth.LastSuperAdmin"), (me.GetProperty("accountStatus").GetString(), last.GetProperty("outcome").GetString(), last.GetProperty("reason").GetString()));
        await again.CreateTaskAsync("Después de actualizar");
    }

    [Fact]
    public async Task AClosureWhoseDecisionCommandWasLost_AsksAuthAgainAfterARestart_WithTheParticipantsOfToday()
    {
        IsolatedApi before = await StartAsync();
        TestSession alice = await before.SignUpAsync("alice");
        await before.Services.SetRoleAsync(alice.UserName, "SuperAdmin", member: true);
        await QueueListener.StopAsync(before, QueueListener.Decisions);
        (_, Guid closure) = await AccountClosures.RequestClosureAsync(before, alice, "api/v1/users/me");
        ParticipantCommand hold = await _probe.NextAsync(before);
        await before.PublishAsync(Guid.NewGuid(), new OwnerDataHeldIntegrationEvent(closure, alice.AuthId, RemoteParticipantProbe.Name, hold.Attempt, DateTimeOffset.UtcNow));
        string? saved = await Eventually.Async(() => AccountClosures.SagaStateAsync(before, closure), state => state == "Deciding", TimeSpan.FromSeconds(30));
        before.Dispose();
        int lost = await LoseAsync(before.Database, "auth.decide-account-closure");

        IsolatedApi after = Restart(before);
        await after.DrainAsync();

        Assert.Equal(("Deciding", 1), (saved, lost));
        Assert.Equal("Rejected", await AccountClosures.SagaStateAsync(after, closure));
        Assert.Equal("Rejected", await AccountClosures.DecisionAsync(after, closure));
    }

    [Fact]
    public async Task AClosureWhoseDecisionReplyWasLost_HearsItAgainAfterARestart()
    {
        IsolatedApi before = await IsolatedApi.StartAsync(_server);
        _apis.Add(before);
        TestSession bob = await before.SignUpAsync("bob");
        await bob.CreateTaskAsync("Embalar");
        await QueueListener.StopAsync(before, QueueListener.Closures);
        (_, Guid closure) = await AccountClosures.RequestClosureAsync(before, bob, "api/v1/users/me");
        string? decision = await Eventually.Async(() => AccountClosures.DecisionAsync(before, closure), outcome => outcome is not null, TimeSpan.FromSeconds(30));
        await Eventually.Async(
            async () =>
            {
                await before.PublishOutboxAsync<AuthDbContext>();
                return await before.QueuedAsync();
            },
            waiting => waiting == 1,
            TimeSpan.FromSeconds(30));
        string? saved = await AccountClosures.SagaStateAsync(before, closure);
        before.Dispose();
        int lost = await LoseAsync(before.Database, "auth.account-deleted");

        IsolatedApi after = Restart(before);
        await after.DrainAsync();

        Assert.Equal(("Completed", "Deciding", 1), (decision, saved, lost));
        Assert.Equal("Completed", await AccountClosures.SagaStateAsync(after, closure));
        Assert.Empty((await after.Services.OwnedRowsAsync(bob.AuthId)).NonZero);
    }

    public void Dispose()
    {
        foreach (IsolatedApi api in _apis)
            api.Dispose();
    }

    private static async Task<string?> DowngradeAsync(IsolatedApi api, Guid closureId)
    {
        using (IServiceScope scope = api.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<UsersDbContext>().GetService<IMigrator>().MigrateAsync(LastMigrationBeforeParticipants, TestContext.Current.CancellationToken);

        return await AccountClosures.SagaStateAsync(api, closureId);
    }

    private static async Task<int> LoseAsync(string database, string messageType)
    {
        await using NpgsqlConnection connection = await TestDatabases.OpenAsync(database);
        await using NpgsqlCommand delete = new(
            "DELETE FROM wolverine.wolverine_incoming_envelopes WHERE status = 'Incoming' AND message_type = $1",
            connection);
        delete.Parameters.Add(new NpgsqlParameter { Value = messageType });
        return await delete.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private async Task<IsolatedApi> StartAsync()
    {
        IsolatedApi api = await IsolatedApi.StartAsync(_server, _probe.Install, RemoteParticipantProbe.Settings);
        _apis.Add(api);
        return api;
    }

    private IsolatedApi Restart(IsolatedApi before)
    {
        _apis.Remove(before);
        IsolatedApi after = IsolatedApi.StartOn(before.Database);
        _apis.Add(after);
        return after;
    }
}

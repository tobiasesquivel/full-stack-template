using System.Text.Json;
using TemplateApp.Features.Auth.Contracts;
using TemplateApp.Features.Auth.Persistence;
using TemplateApp.Tests.Support;
using TemplateApp.Tests.Support.Bus;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Closures;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Probes;
using TemplateApp.Tests.Support.Rows;
using Xunit;

namespace TemplateApp.Features.Users.OrchestrateAccountClosure;

public sealed class AccountClosureSagaTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);

    private readonly string _server;
    private readonly List<IsolatedApi> _apis = [];

    public AccountClosureSagaTests(PostgresFixture postgres)
    {
        _server = postgres.ConnectionString;
    }

    [Fact]
    public async Task TheMonolithRestartsMidClosure_AndTheClosureResumesFromItsSavedState()
    {
        IsolatedApi before = await StartAsync();
        TestSession bob = await before.SignUpAsync("bob");
        await bob.CreateTaskAsync("Embalar");
        await bob.CreateTaskAsync("Despachar");
        await bob.CreateProjectAsync("Mudanza");
        await before.DrainAsync();
        await QueueListener.StopAsync(before, QueueListener.Closures);

        (_, Guid closure) = await AccountClosures.RequestClosureAsync(before, bob, "api/v1/users/me");
        Assert.Equal("Completed", await Eventually.Async(() => AccountClosures.DecisionAsync(before, closure), decision => decision is not null, Wait));
        await before.PublishOutboxAsync<AuthDbContext>();
        long waiting = await before.QueuedAsync();
        string? midState = await AccountClosures.SagaStateAsync(before, closure);
        before.Dispose();

        IsolatedApi after = Restart(before);
        using RecordedMeasurements finished = new(after.Services, "TemplateApp.Users", "templateapp.account_closures.finished");
        await after.DrainAsync();

        Assert.Equal(("Deciding", 1L), (midState, waiting));
        Assert.Equal("Completed", await AccountClosures.SagaStateAsync(after, closure));
        Assert.Empty((await after.Services.OwnedRowsAsync(bob.AuthId)).NonZero);
        Assert.Equal(1, await after.Services.CountAsync($"""SELECT count(*) AS "Value" FROM tasks."DeletedOwners" WHERE "OwnerId" = {bob.AuthId}"""));
        Assert.Equal(["completed"], finished.Values.Select(v => (string)v.Tags["templateapp.account_closure.outcome"]!));
    }

    [Fact]
    public async Task AClosureStuckPastItsDeadline_IsMarkedOverdue_AndStillFinishesWhenAuthComesBack()
    {
        IsolatedApi api = await StartAsync(settings: new() { ["AccountClosure:OverdueAfterSeconds"] = "1" });
        using RecordedMeasurements overdue = new(api.Services, "TemplateApp.Users", "templateapp.account_closures.overdue");
        TestSession bob = await api.SignUpAsync("bob");
        await QueueListener.StopAsync(api, QueueListener.Decisions);

        (_, Guid closure) = await AccountClosures.RequestClosureAsync(api, bob, "api/v1/users/me");
        Assert.True(await Eventually.Async(() => OverdueAsync(api, closure), late => late, Wait));
        JsonElement stuck = await AccountClosures.ClosureAsync(bob, closure);
        JsonElement whileStuck = await AccountClosures.MeAsync(bob, "api/v1/users/me");
        await QueueListener.StartAsync(api, QueueListener.Decisions);
        await api.DrainAsync();

        Assert.Equal(("deciding", true), (stuck.GetProperty("state").GetString(), stuck.GetProperty("overdue").GetBoolean()));
        Assert.Equal("closing", whileStuck.GetProperty("accountStatus").GetString());
        Assert.Equal(["Deciding"], overdue.Values.Select(v => (string)v.Tags["templateapp.account_closure.state"]!));
        Assert.Equal("Completed", await AccountClosures.SagaStateAsync(api, closure));
        Assert.True(await OverdueAsync(api, closure));
    }

    [Fact]
    public async Task ADecisionThatArrivesBeforeTheHoldReply_StillCompletesTheClosure()
    {
        IsolatedApi api = await StartAsync(RemoteParticipantProbe.Settings, new RemoteParticipantProbe());
        TestSession bob = await api.SignUpAsync("bob");
        (_, Guid closure) = await AccountClosures.RequestClosureAsync(api, bob, "api/v1/users/me");
        string? waiting = await AccountClosures.SagaStateAsync(api, closure);

        await api.PublishAsync(Guid.NewGuid(), new AccountDeletedInfo(closure, bob.AuthId, DateTimeOffset.UtcNow));
        await api.DrainAsync();

        Assert.Equal("Holding", waiting);
        Assert.Equal("Completed", await AccountClosures.SagaStateAsync(api, closure));
        Assert.Equal(0, (await api.Services.OwnedRowsAsync(bob.AuthId))["users.UserProfiles"]);
        Assert.Null(await AccountClosures.DecisionAsync(api, closure));
    }

    [Fact]
    public async Task AReplyForAFinishedClosure_IsIgnored_AndSendsNoSecondCommand()
    {
        IsolatedApi api = await StartAsync();
        TestSession bob = await api.SignUpAsync("bob");
        (_, Guid closure) = await AccountClosures.RequestClosureAsync(api, bob, "api/v1/users/me");
        await api.DrainAsync();

        await api.PublishAsync(Guid.NewGuid(), Held(closure, bob));
        await api.DrainAsync();

        Assert.Equal("Completed", await AccountClosures.SagaStateAsync(api, closure));
        Assert.Null(await api.DeadLettersAsync());
        Assert.Equal(1, await api.Services.CountAsync($"""SELECT count(*) AS "Value" FROM auth."InboxMessages" WHERE "Consumer" = 'auth.account-closures'"""));
    }

    [Fact]
    public async Task AReplyForAClosureTheOrchestratorNeverOpened_IsIgnored_AndDecidesNothing()
    {
        IsolatedApi api = await StartAsync();
        TestSession bob = await api.SignUpAsync("bob");
        Guid closure = Guid.CreateVersion7();

        await api.PublishAsync(Guid.NewGuid(), Held(closure, bob));
        await api.DrainAsync();

        Assert.Null(await AccountClosures.SagaStateAsync(api, closure));
        Assert.Null(await AccountClosures.DecisionAsync(api, closure));
        Assert.Null(await api.DeadLettersAsync());
        Assert.Equal(1, (await api.Services.OwnedRowsAsync(bob.AuthId))["auth.AspNetUsers"]);
    }

    [Fact]
    public async Task AReplyInAVersionTheOrchestratorDoesNotRead_GoesToTheDeadLetters()
    {
        IsolatedApi api = await StartAsync();
        TestSession bob = await api.SignUpAsync("bob");

        await api.PublishAsync(Guid.NewGuid(), Held(Guid.CreateVersion7(), bob), version: "2");
        await api.UntilHandledAsync();

        Assert.Equal("users.owner-data-held:TemplateApp.Infrastructure.Messaging.Bus.UnreadableMessageException", await api.DeadLettersAsync());
    }

    public void Dispose()
    {
        foreach (IsolatedApi api in _apis)
            api.Dispose();
    }

    private static OwnerDataHeldIntegrationEvent Held(Guid closure, TestSession owner) =>
        new(closure, owner.AuthId, RemoteParticipantProbe.Name, Guid.NewGuid(), DateTimeOffset.UtcNow);

    private static async Task<bool> OverdueAsync(IsolatedApi api, Guid closureId) =>
        await api.Services.TextAsync($"""SELECT "Overdue"::text AS "Value" FROM users."AccountClosureSagas" WHERE "ClosureId" = {closureId}""") == "true";

    private async Task<IsolatedApi> StartAsync(Dictionary<string, string>? settings = null, RemoteParticipantProbe? probe = null)
    {
        IsolatedApi api = await IsolatedApi.StartAsync(_server, services => probe?.Install(services), settings);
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

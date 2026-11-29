using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using TemplateApp.Features.Auth.Persistence;
using TemplateApp.Features.Tasks.Persistence;
using TemplateApp.Features.Users.DeleteUser;
using TemplateApp.Infrastructure.Persistence.Ownership;
using TemplateApp.Tests.Messaging;
using TemplateApp.Tests.Support.Closures;
using TemplateApp.Tests.Support;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Rows;
using Xunit;

namespace TemplateApp.Features.Users.OrchestrateAccountClosure;

public sealed class AccountClosureParticipantsTests : IAsyncDisposable
{
    private const string ProbeQueue = "probe.account-closures";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);

    private readonly string _server;
    private readonly RabbitMqFixture _rabbit;
    private readonly List<IsolatedApi> _apis = [];
    private readonly List<TaskEventsBroker> _brokers = [];

    public AccountClosureParticipantsTests(PostgresFixture postgres, RabbitMqFixture rabbit)
    {
        _server = postgres.ConnectionString;
        _rabbit = rabbit;
    }

    [Fact]
    public async Task AParticipantDeclaredInTheConfiguration_HoldsTheClosureUntilItAnswers_AndIsReleasedWhenAuthRejects()
    {
        (IsolatedApi api, TaskEventsBroker broker) = await StartAsync(new Dictionary<string, string> { ["AccountClosure:RemoteParticipants:1"] = "Probe" });
        await broker.ListenAsParticipantAsync(ProbeQueue);
        TestSession alice = await SuperAdminAsync(api);

        (_, Guid closure) = await AccountClosures.RequestClosureAsync(api, alice, "api/v1/users/me");
        Command hold = await NextCommandAsync(api, broker);
        string waitingForTheProbe = await Eventually.Async(() => PublishThenAwaitingAsync(api, closure), awaiting => awaiting == "Holding:Probe", Wait);
        string? decisionBeforeTheProbe = await AccountClosures.DecisionAsync(api, closure);
        await broker.PublishHeldReplyAsync(Guid.NewGuid(), closure, alice.AuthId, "Probe", hold.Attempt);
        Command release = await NextCommandAsync(api, broker);
        string releasingWithoutTheProbe = await Eventually.Async(() => PublishThenAwaitingAsync(api, closure), awaiting => awaiting == "Releasing:Probe", Wait);
        JsonElement whileReleasing = await AccountClosures.MeAsync(alice, "api/v1/users/me");
        await broker.PublishReleasedReplyAsync(Guid.NewGuid(), closure, alice.AuthId, "Probe", release.Attempt);
        await api.DrainAsync();

        Assert.Equal(("users.hold-owner-data", "Tasks,Probe", "Holding:Probe", null), (hold.Name, hold.Participants, waitingForTheProbe, decisionBeforeTheProbe));
        Assert.Equal(("users.release-owner-data", "Tasks,Probe", "Releasing:Probe"), (release.Name, release.Participants, releasingWithoutTheProbe));
        Assert.Equal("closing", whileReleasing.GetProperty("accountStatus").GetString());
        Assert.Equal("Rejected", await AccountClosures.SagaStateAsync(api, closure));
        Assert.Equal(0, await DeleteUserBrokerTests.HoldsAsync(api, alice.AuthId));
        JsonElement me = await AccountClosures.MeAsync(alice, "api/v1/users/me");
        Assert.Equal(("active", "rejected"), (me.GetProperty("accountStatus").GetString(), me.GetProperty("lastClosure").GetProperty("outcome").GetString()));
    }

    [Fact]
    public async Task AReplyToAnotherAttempt_DoesNotMoveTheClosure()
    {
        (IsolatedApi api, TaskEventsBroker broker) = await StartAsync(new Dictionary<string, string> { ["AccountClosure:RemoteParticipants:1"] = "Probe" });
        await broker.ListenAsParticipantAsync(ProbeQueue);
        TestSession bob = await api.SignUpAsync("bob");

        (_, Guid closure) = await AccountClosures.RequestClosureAsync(api, bob, "api/v1/users/me");
        Command hold = await NextCommandAsync(api, broker);
        Assert.Equal("Holding:Probe", await Eventually.Async(() => PublishThenAwaitingAsync(api, closure), awaiting => awaiting == "Holding:Probe", Wait));
        Guid stale = Guid.NewGuid();
        await broker.PublishHeldReplyAsync(stale, closure, bob.AuthId, "Probe", Guid.NewGuid());
        await Eventually.Async(() => HandledAsync(api, stale), handled => handled, Wait);
        string afterTheStaleReply = await PublishThenAwaitingAsync(api, closure);
        await broker.PublishHeldReplyAsync(Guid.NewGuid(), closure, bob.AuthId, "Probe", hold.Attempt);
        await api.DrainAsync();

        Assert.Equal("Holding:Probe", afterTheStaleReply);
        Assert.Equal("Completed", await AccountClosures.SagaStateAsync(api, closure));
    }

    [Fact]
    public async Task ACommandLostBecauseTheParticipantWasNotListening_IsSentAgain_AndTheClosureFinishes()
    {
        (IsolatedApi api, TaskEventsBroker broker) = await StartAsync(new Dictionary<string, string>
        {
            ["AccountClosure:RemoteParticipants:1"] = "Probe",
            ["AccountClosure:ResendAfterSeconds"] = "2",
        });
        TestSession bob = await api.SignUpAsync("bob");

        (_, Guid closure) = await AccountClosures.RequestClosureAsync(api, bob, "api/v1/users/me");
        Assert.Equal("Holding:Probe", await Eventually.Async(() => PublishThenAwaitingAsync(api, closure), awaiting => awaiting == "Holding:Probe", Wait));
        await broker.ListenAsParticipantAsync(ProbeQueue);
        Command resent = await NextCommandAsync(api, broker);
        await broker.PublishHeldReplyAsync(Guid.NewGuid(), closure, bob.AuthId, "Probe", resent.Attempt);
        await api.DrainAsync();

        Assert.Equal(("users.hold-owner-data", "Probe"), (resent.Name, resent.Participants));
        Assert.Equal("Completed", await AccountClosures.SagaStateAsync(api, closure));
        Assert.Empty((await api.Pair.OwnedRowsAsync(bob.AuthId)).NonZero);
    }

    [Fact]
    public async Task ACommandThatDoesNotNameTasks_DoesNotHoldItsTasks()
    {
        (IsolatedApi api, TaskEventsBroker broker) = await StartAsync(new Dictionary<string, string> { ["AccountClosure:RemoteParticipants:0"] = "Probe" });
        await broker.ListenAsParticipantAsync(ProbeQueue);
        TestSession alice = await SuperAdminAsync(api);

        (_, Guid closure) = await AccountClosures.RequestClosureAsync(api, alice, "api/v1/users/me");
        Command hold = await NextCommandAsync(api, broker);
        await Eventually.Async(() => broker.CountAsync("tasks.account-closures"), waiting => waiting == 0, Wait);
        long holdsWhileClosing = await DeleteUserBrokerTests.HoldsAsync(api, alice.AuthId);
        await broker.PublishHeldReplyAsync(Guid.NewGuid(), closure, alice.AuthId, "Probe", hold.Attempt);
        Command release = await NextCommandAsync(api, broker);
        await broker.PublishReleasedReplyAsync(Guid.NewGuid(), closure, alice.AuthId, "Probe", release.Attempt);
        await api.DrainAsync();

        Assert.Equal(("Probe", 0L), (hold.Participants, holdsWhileClosing));
        Assert.Equal("Rejected", await AccountClosures.SagaStateAsync(api, closure));
        await alice.CreateTaskAsync("Tasks nunca la retuvo");
    }

    [Fact]
    public async Task WithNoParticipant_TheClosureCompletesWithOnlyAuthAndUsers()
    {
        IsolatedApi api = await IsolatedApi.StartAsync(_server, _rabbit.Uri, services =>
        {
            services.RemoveAll<IAccountClosureParticipant>();
            services.AddSingleton<IOptions<AccountClosureOptions>>(sp => Options.Create(sp.GetRequiredService<IOptionsMonitor<AccountClosureOptions>>().CurrentValue with { RemoteParticipants = [] }));
        });
        _apis.Add(api);
        TaskEventsBroker broker = await TaskEventsBroker.ConnectAsync(_rabbit, api.Prefix);
        _brokers.Add(broker);
        TestSession bob = await api.SignUpAsync("bob");

        (_, Guid closure) = await AccountClosures.RequestClosureAsync(api, bob, "api/v1/users/me");
        await api.DrainAsync();

        Assert.Equal("Completed", await AccountClosures.SagaStateAsync(api, closure));
        Assert.Equal("Completed", await AccountClosures.DecisionAsync(api, closure));
        Assert.Equal(0u, await broker.CountAsync("tasks.account-closures"));
        OwnedRows rows = await api.Pair.OwnedRowsAsync(bob.AuthId);
        Assert.Equal(0, rows["auth.AspNetUsers"]);
        Assert.Equal(0, rows["users.UserProfiles"]);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (TaskEventsBroker broker in _brokers)
            await broker.DisposeAsync();
        foreach (IsolatedApi api in _apis)
            api.Dispose();
    }

    private async Task<(IsolatedApi Api, TaskEventsBroker Broker)> StartAsync(IReadOnlyDictionary<string, string> settings)
    {
        IsolatedApi api = await IsolatedApi.StartAsync(_server, _rabbit.Uri, settings: settings);
        _apis.Add(api);
        TaskEventsBroker broker = await TaskEventsBroker.ConnectAsync(_rabbit, api.Prefix);
        _brokers.Add(broker);
        return (api, broker);
    }

    private static async Task<TestSession> SuperAdminAsync(IsolatedApi api)
    {
        TestSession alice = await api.SignUpAsync("alice");
        await api.Pair.Monolith.Services.SetRoleAsync(alice.UserName, "SuperAdmin", member: true);
        return alice;
    }

    private static async Task<Command> NextCommandAsync(IsolatedApi api, TaskEventsBroker broker)
    {
        DateTime deadline = DateTime.UtcNow + Wait;
        while (DateTime.UtcNow < deadline)
        {
            await api.PublishOutboxAsync<TasksDbContext>();
            await api.PublishOutboxAsync<AuthDbContext>();
            if (await broker.TakeAsync(ProbeQueue) is { } message)
            {
                using JsonDocument body = JsonDocument.Parse(message.Body);
                return new Command(
                    message.RoutingKey,
                    body.RootElement.GetProperty("attempt").GetGuid(),
                    string.Join(',', body.RootElement.GetProperty("participants").EnumerateArray().Select(p => p.GetString())));
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException($"The probe participant received no command in {Wait}.");
    }

    private static async Task<string> PublishThenAwaitingAsync(IsolatedApi api, Guid closureId)
    {
        await api.PublishOutboxAsync<TasksDbContext>();
        await api.PublishOutboxAsync<AuthDbContext>();
        return await api.Pair.Monolith.Services.TextAsync(
            $"""SELECT "State" || ':' || array_to_string("Awaiting", ',') AS "Value" FROM users."AccountClosureSagas" WHERE "ClosureId" = {closureId}""") ?? string.Empty;
    }

    private static async Task<bool> HandledAsync(IsolatedApi api, Guid messageId) =>
        await api.Pair.Monolith.Services.CountAsync(
            $"""SELECT count(*) AS "Value" FROM wolverine.wolverine_incoming_envelopes WHERE status = 'Handled' AND id = {messageId}""") == 1;

    private sealed record Command(string Name, Guid Attempt, string Participants);
}

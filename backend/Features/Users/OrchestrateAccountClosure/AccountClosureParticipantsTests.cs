using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using TemplateApp.Features.Auth.Persistence;
using TemplateApp.Features.Tasks.Persistence;
using TemplateApp.Features.Users.DeleteUser;
using TemplateApp.Infrastructure.Persistence.Ownership;
using TemplateApp.Tests.Messaging;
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
        IsolatedApi api = await IsolatedApi.StartAsync(_server, _rabbit.Uri, settings: new Dictionary<string, string> { ["AccountClosure:RemoteParticipants:1"] = "Probe" });
        _apis.Add(api);
        TaskEventsBroker broker = await TaskEventsBroker.ConnectAsync(_rabbit, api.Prefix);
        _brokers.Add(broker);
        await broker.ListenAsParticipantAsync(ProbeQueue);
        TestSession alice = await api.SignUpAsync("alice");
        await api.Pair.Monolith.Services.SetRoleAsync(alice.UserName, "SuperAdmin", member: true);

        (_, Guid closure) = await DeleteUserTests.RequestClosureAsync(api, alice, "api/v1/users/me");
        string hold = await NextCommandAsync(api, broker);
        string waitingForTheProbe = await Eventually.Async(() => PublishThenAwaitingAsync(api, closure), awaiting => awaiting == "Holding:Probe", Wait);
        string? decisionBeforeTheProbe = await DeleteUserBrokerTests.DecisionAsync(api, closure);
        await broker.PublishHeldReplyAsync(Guid.NewGuid(), closure, alice.AuthId, "Probe");
        string release = await NextCommandAsync(api, broker);
        string releasingWithoutTheProbe = await Eventually.Async(() => PublishThenAwaitingAsync(api, closure), awaiting => awaiting == "Releasing:Probe", Wait);
        JsonElement whileReleasing = await DeleteUserTests.MeAsync(alice, "api/v1/users/me");
        await broker.PublishReleasedReplyAsync(Guid.NewGuid(), closure, alice.AuthId, "Probe");
        await api.DrainAsync();

        Assert.Equal(("users.hold-owner-data", "Holding:Probe", null), (hold, waitingForTheProbe, decisionBeforeTheProbe));
        Assert.Equal(("users.release-owner-data", "Releasing:Probe"), (release, releasingWithoutTheProbe));
        Assert.Equal("closing", whileReleasing.GetProperty("accountStatus").GetString());
        Assert.Equal("Rejected", await DeleteUserBrokerTests.SagaStateAsync(api, closure));
        Assert.Equal(0, await DeleteUserBrokerTests.HoldsAsync(api, alice.AuthId));
        JsonElement me = await DeleteUserTests.MeAsync(alice, "api/v1/users/me");
        Assert.Equal(("active", "rejected"), (me.GetProperty("accountStatus").GetString(), me.GetProperty("lastClosure").GetProperty("outcome").GetString()));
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
        await bob.CreateTaskAsync("Queda en Tasks");

        (_, Guid closure) = await DeleteUserTests.RequestClosureAsync(api, bob, "api/v1/users/me");
        await api.DrainAsync();

        Assert.Equal("Completed", await DeleteUserBrokerTests.SagaStateAsync(api, closure));
        Assert.Equal("Completed", await DeleteUserBrokerTests.DecisionAsync(api, closure));
        Assert.Equal(0u, await broker.CountAsync("tasks.account-closures"));
        Assert.Equal(0, await DeleteUserBrokerTests.HoldsAsync(api, bob.AuthId));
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

    private static async Task<string> NextCommandAsync(IsolatedApi api, TaskEventsBroker broker)
    {
        DateTime deadline = DateTime.UtcNow + Wait;
        while (DateTime.UtcNow < deadline)
        {
            await api.PublishOutboxAsync<TasksDbContext>();
            await api.PublishOutboxAsync<AuthDbContext>();
            if (await broker.TakeAsync(ProbeQueue) is { } message)
                return message.RoutingKey;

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
}

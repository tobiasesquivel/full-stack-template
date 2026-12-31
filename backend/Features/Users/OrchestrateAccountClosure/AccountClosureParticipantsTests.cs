using System.Text.Json;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TemplateApp.Infrastructure.Persistence.Ownership;
using TemplateApp.Tests.Support.Bus;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Closures;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Rows;
using Xunit;

namespace TemplateApp.Features.Users.OrchestrateAccountClosure;

public sealed class AccountClosureParticipantsTests : IDisposable
{
    private readonly string _server;
    private readonly RemoteParticipantProbe _probe = new();
    private readonly List<IsolatedApi> _apis = [];

    public AccountClosureParticipantsTests(PostgresFixture postgres)
    {
        _server = postgres.ConnectionString;
    }

    [Fact]
    public async Task AParticipantDeclaredInTheConfiguration_HoldsTheClosureUntilItAnswers_AndIsReleasedWhenAuthRejects()
    {
        IsolatedApi api = await StartAsync(RemoteParticipantProbe.Settings);
        TestSession alice = await api.SignUpAsync("alice");
        await api.Services.SetRoleAsync(alice.UserName, "SuperAdmin", member: true);

        (_, Guid closure) = await AccountClosures.RequestClosureAsync(api, alice, "api/v1/users/me");
        ParticipantCommand hold = await _probe.NextAsync(api);
        string waitingForTheProbe = await AwaitingAsync(api, closure);
        string? decisionBeforeTheProbe = await AccountClosures.DecisionAsync(api, closure);
        await api.PublishAsync(Guid.NewGuid(), Held(closure, alice, hold.Attempt));
        ParticipantCommand release = await _probe.NextAsync(api);
        string releasingWithoutTheProbe = await AwaitingAsync(api, closure);
        JsonElement whileReleasing = await AccountClosures.MeAsync(alice, "api/v1/users/me");
        await api.PublishAsync(Guid.NewGuid(), new OwnerDataReleasedIntegrationEvent(closure, alice.AuthId, RemoteParticipantProbe.Name, release.Attempt, DateTimeOffset.UtcNow));
        await api.DrainAsync();

        Assert.Equal((RemoteParticipantProbe.Hold, "Probe", "Holding:Probe", null), (hold.Name, hold.Participants, waitingForTheProbe, decisionBeforeTheProbe));
        Assert.Equal((RemoteParticipantProbe.Release, "Probe", "Releasing:Probe"), (release.Name, release.Participants, releasingWithoutTheProbe));
        Assert.Equal("closing", whileReleasing.GetProperty("accountStatus").GetString());
        Assert.Equal("Rejected", await AccountClosures.SagaStateAsync(api, closure));
        JsonElement me = await AccountClosures.MeAsync(alice, "api/v1/users/me");
        Assert.Equal(("active", "rejected"), (me.GetProperty("accountStatus").GetString(), me.GetProperty("lastClosure").GetProperty("outcome").GetString()));
    }

    [Fact]
    public async Task AReplyToAnotherAttempt_DoesNotMoveTheClosure()
    {
        IsolatedApi api = await StartAsync(RemoteParticipantProbe.Settings);
        TestSession bob = await api.SignUpAsync("bob");

        (_, Guid closure) = await AccountClosures.RequestClosureAsync(api, bob, "api/v1/users/me");
        ParticipantCommand hold = await _probe.NextAsync(api);
        await api.PublishAsync(Guid.NewGuid(), Held(closure, bob, Guid.NewGuid()));
        await api.UntilHandledAsync();
        string afterTheStaleReply = await AwaitingAsync(api, closure);
        await api.PublishAsync(Guid.NewGuid(), Held(closure, bob, hold.Attempt));
        await api.DrainAsync();

        Assert.Equal("Holding:Probe", afterTheStaleReply);
        Assert.Equal("Completed", await AccountClosures.SagaStateAsync(api, closure));
    }

    [Fact]
    public async Task ACommandLostBecauseTheParticipantWasNotListening_IsSentAgain_AndTheClosureFinishes()
    {
        IsolatedApi api = await StartAsync(new Dictionary<string, string>(RemoteParticipantProbe.Settings) { ["AccountClosure:ResendAfterSeconds"] = "2" });
        TestSession bob = await api.SignUpAsync("bob");
        _probe.Listening = false;

        (_, Guid closure) = await AccountClosures.RequestClosureAsync(api, bob, "api/v1/users/me");
        await api.UntilHandledAsync();
        string waiting = await AwaitingAsync(api, closure);
        _probe.Listening = true;
        ParticipantCommand resent = await _probe.NextAsync(api);
        await api.PublishAsync(Guid.NewGuid(), Held(closure, bob, resent.Attempt));
        await api.DrainAsync();

        Assert.Equal("Holding:Probe", waiting);
        Assert.Equal((RemoteParticipantProbe.Hold, "Probe"), (resent.Name, resent.Participants));
        Assert.Equal("Completed", await AccountClosures.SagaStateAsync(api, closure));
        Assert.Empty((await api.Services.OwnedRowsAsync(bob.AuthId)).NonZero);
    }

    [Fact]
    public async Task WithNoParticipant_TheClosureCompletesWithOnlyAuthAndUsers()
    {
        IsolatedApi api = await IsolatedApi.StartAsync(_server, services => services.RemoveAll<IAccountClosureParticipant>());
        _apis.Add(api);
        TestSession bob = await api.SignUpAsync("bob");

        (_, Guid closure) = await AccountClosures.RequestClosureAsync(api, bob, "api/v1/users/me");
        await api.DrainAsync();

        Assert.Equal("Completed", await AccountClosures.SagaStateAsync(api, closure));
        Assert.Equal("Completed", await AccountClosures.DecisionAsync(api, closure));
        OwnedRows rows = await api.Services.OwnedRowsAsync(bob.AuthId);
        Assert.Equal(0, rows["auth.AspNetUsers"]);
        Assert.Equal(0, rows["users.UserProfiles"]);
    }

    [Fact]
    public async Task AClosureWaitingForAParticipantThatIsNoLongerDeclared_CompletesAfterARestart()
    {
        IsolatedApi before = await StartAsync(RemoteParticipantProbe.Settings);
        TestSession bob = await before.SignUpAsync("bob");
        (_, Guid closure) = await AccountClosures.RequestClosureAsync(before, bob, "api/v1/users/me");
        await _probe.NextAsync(before);
        string waiting = await AwaitingAsync(before, closure);
        before.Dispose();

        IsolatedApi after = Restart(before);
        await after.DrainAsync();

        Assert.Equal("Holding:Probe", waiting);
        Assert.Equal("Completed", await AccountClosures.SagaStateAsync(after, closure));
        Assert.Empty((await after.Services.OwnedRowsAsync(bob.AuthId)).NonZero);
    }

    [Fact]
    public async Task ARejectionWaitingForAParticipantThatIsNoLongerDeclared_EndsAfterARestart()
    {
        IsolatedApi before = await StartAsync(RemoteParticipantProbe.Settings);
        TestSession alice = await before.SignUpAsync("alice");
        await before.Services.SetRoleAsync(alice.UserName, "SuperAdmin", member: true);
        (_, Guid closure) = await AccountClosures.RequestClosureAsync(before, alice, "api/v1/users/me");
        ParticipantCommand hold = await _probe.NextAsync(before);
        await before.PublishAsync(Guid.NewGuid(), Held(closure, alice, hold.Attempt));
        await _probe.NextAsync(before);
        string waiting = await AwaitingAsync(before, closure);
        before.Dispose();

        IsolatedApi after = Restart(before);
        await after.DrainAsync();

        Assert.Equal("Releasing:Probe", waiting);
        Assert.Equal("Rejected", await AccountClosures.SagaStateAsync(after, closure));
        JsonElement me = await AccountClosures.MeAsync(alice.CopyTo(after.CreateClient()), "api/v1/users/me");
        Assert.Equal(("active", "Auth.LastSuperAdmin"), (me.GetProperty("accountStatus").GetString(), me.GetProperty("lastClosure").GetProperty("reason").GetString()));
    }

    public void Dispose()
    {
        foreach (IsolatedApi api in _apis)
            api.Dispose();
    }

    private static OwnerDataHeldIntegrationEvent Held(Guid closure, TestSession owner, Guid attempt) =>
        new(closure, owner.AuthId, RemoteParticipantProbe.Name, attempt, DateTimeOffset.UtcNow);

    private async Task<IsolatedApi> StartAsync(IReadOnlyDictionary<string, string> settings)
    {
        IsolatedApi api = await IsolatedApi.StartAsync(_server, _probe.Install, settings);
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

    private static async Task<string> AwaitingAsync(IsolatedApi api, Guid closureId) =>
        await api.Services.TextAsync(
            $"""SELECT "State" || ':' || array_to_string("Awaiting", ',') AS "Value" FROM users."AccountClosureSagas" WHERE "ClosureId" = {closureId}""") ?? string.Empty;
}

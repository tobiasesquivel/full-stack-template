using System.Text.Json;
using TemplateApp.Features.Auth.Contracts;
using TemplateApp.Tests.Support.Closures;
using TemplateApp.Tests.Support.Bus;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Probes;
using TemplateApp.Tests.Support.Rows;
using Xunit;

namespace TemplateApp.Features.Users.CancelAccountClosure;

public sealed class CancelAccountClosureTests : IDisposable
{
    private readonly string _server;
    private readonly List<IsolatedApi> _apis = [];

    public CancelAccountClosureTests(PostgresFixture postgres)
    {
        _server = postgres.ConnectionString;
    }

    [Fact]
    public async Task ARejectionThatArrivesAfterTheClosureEnded_TwiceWithTheSameId_ChangesNothing()
    {
        IsolatedApi api = await IsolatedApi.StartAsync(_server);
        _apis.Add(api);
        using RecordedMeasurements finished = new(api.Services, "TemplateApp.Users", "templateapp.account_closures.finished");
        TestSession alice = await api.SignUpAsync("alice");
        await api.Services.SetRoleAsync(alice.UserName, "SuperAdmin", member: true);
        (_, Guid closure) = await AccountClosures.RequestClosureAsync(api, alice, "api/v1/users/me");
        await api.DrainAsync();
        long version = await VersionAsync(api, closure);
        Guid message = Guid.NewGuid();

        await api.PublishAsync(message, new AccountClosureRejectedInfo(closure, alice.AuthId, "Auth.LastSuperAdmin", DateTimeOffset.UtcNow));
        await api.PublishAsync(message, new AccountClosureRejectedInfo(closure, alice.AuthId, "Auth.LastSuperAdmin", DateTimeOffset.UtcNow));
        await api.DrainAsync();

        Assert.Equal("Rejected", await AccountClosures.SagaStateAsync(api, closure));
        Assert.Equal(version, await VersionAsync(api, closure));
        JsonElement me = await AccountClosures.MeAsync(alice, "api/v1/users/me");
        Assert.Equal("active", me.GetProperty("accountStatus").GetString());
        Assert.Equal(closure, me.GetProperty("lastClosure").GetProperty("closureId").GetGuid());
        Assert.Single(finished.Values);
    }

    public void Dispose()
    {
        foreach (IsolatedApi api in _apis)
            api.Dispose();
    }

    private static Task<long> VersionAsync(IsolatedApi api, Guid closureId) =>
        api.Services.CountAsync($"""SELECT "Version"::bigint AS "Value" FROM users."AccountClosureSagas" WHERE "ClosureId" = {closureId}""");
}

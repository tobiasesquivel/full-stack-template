using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Infrastructure.Persistence.Ownership;
using TemplateApp.Tests.Support.Contexts;
using TemplateApp.Tests.Support.Hosts;
using Xunit;

namespace TemplateApp.Tests.Hosting;

public sealed class AccountClosureParticipationTests : IDisposable
{
    private readonly string _server;
    private readonly List<IsolatedApi> _apis = [];

    public AccountClosureParticipationTests(PostgresFixture postgres)
    {
        _server = postgres.ConnectionString;
    }

    [Fact]
    public async Task EveryFeatureThatKeepsRowsOfAnOwner_TakesPartInTheAccountClosure()
    {
        IsolatedApi api = await StartAsync();

        Assert.Empty(ClosureParticipation.MissingParticipants(api.Services));
    }

    [Fact]
    public async Task AContextWithRowsOfAnOwner_FailsWithoutAParticipant_AndPassesWithOne()
    {
        IsolatedApi without = await StartAsync(ProbeDbContext.Register);
        IsolatedApi with = await StartAsync(services =>
        {
            ProbeDbContext.Register(services);
            services.AddScoped<IAccountClosureParticipant, ProbeClosureParticipant>();
        });

        Assert.Equal(["TemplateApp.Tests.Support.Contexts no implementa IAccountClosureParticipant"], ClosureParticipation.MissingParticipants(without.Services));
        Assert.Empty(ClosureParticipation.MissingParticipants(with.Services));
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

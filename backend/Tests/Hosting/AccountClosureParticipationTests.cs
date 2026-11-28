using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TemplateApp.Features.Users.OrchestrateAccountClosure;
using TemplateApp.Infrastructure.Persistence.Ownership;
using TemplateApp.Tests.Support.Contexts;
using TemplateApp.Tests.Support.Hosts;
using Xunit;

namespace TemplateApp.Tests.Hosting;

public sealed class AccountClosureParticipationTests : IDisposable
{
    private readonly string _server;
    private readonly RabbitMqFixture _rabbit;
    private readonly List<IsolatedApi> _apis = [];

    public AccountClosureParticipationTests(PostgresFixture postgres, RabbitMqFixture rabbit)
    {
        _server = postgres.ConnectionString;
        _rabbit = rabbit;
    }

    [Fact]
    public async Task EveryFeatureThatKeepsRowsOfAnOwner_TakesPartInTheAccountClosure()
    {
        IsolatedApi api = await StartAsync();

        Assert.Empty(ClosureParticipation.MissingParticipants(api.Pair));
    }

    [Fact]
    public async Task AContextInTheMonolithWithRowsOfAnOwner_FailsWithoutAParticipant_AndPassesWithOne()
    {
        IsolatedApi without = await StartAsync(configure: InTheMonolith(ProbeDbContext.Register));
        IsolatedApi with = await StartAsync(configure: InTheMonolith(services =>
        {
            ProbeDbContext.Register(services);
            services.AddScoped<IAccountClosureParticipant, ProbeClosureParticipant>();
        }));

        Assert.Equal(["Monolith: TemplateApp.Tests.Support.Contexts"], ClosureParticipation.MissingParticipants(without.Pair));
        Assert.Empty(ClosureParticipation.MissingParticipants(with.Pair));
    }

    [Fact]
    public async Task AContextInAnotherProcessWithRowsOfAnOwner_FailsWhenItDoesNotListenToTheClosure()
    {
        IsolatedApi api = await StartAsync(configureTasks: ProbeDbContext.Register);

        Assert.Equal(["Tasks: TemplateApp.Tests.Support.Contexts"], ClosureParticipation.MissingParticipants(api.Pair));
    }

    [Fact]
    public async Task TasksStopsTakingPart_WhenTheMonolithNoLongerDeclaresIt()
    {
        IsolatedApi api = await StartAsync(configure: services =>
            services.AddSingleton<IOptions<AccountClosureOptions>>(Options.Create(new AccountClosureOptions())));

        Assert.Equal(["Tasks: Tasks"], ClosureParticipation.MissingParticipants(api.Pair));
    }

    public void Dispose()
    {
        foreach (IsolatedApi api in _apis)
            api.Dispose();
    }

    private static Action<IServiceCollection> InTheMonolith(Action<IServiceCollection> configure) =>
        services =>
        {
            if (services.Any(service => service.ServiceType == typeof(IAccountClosureSteps)))
                configure(services);
        };

    private async Task<IsolatedApi> StartAsync(Action<IServiceCollection>? configure = null, Action<IServiceCollection>? configureTasks = null)
    {
        IsolatedApi api = await IsolatedApi.StartAsync(_server, _rabbit.Uri, configure, configureTasks: configureTasks);
        _apis.Add(api);
        return api;
    }
}

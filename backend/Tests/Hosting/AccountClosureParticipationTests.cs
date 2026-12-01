using Microsoft.Extensions.DependencyInjection;
#if (LABORATORIO)
using Microsoft.Extensions.Options;
#endif
using TemplateApp.Features.Users.OrchestrateAccountClosure;
using TemplateApp.Infrastructure.Persistence.Ownership;
using TemplateApp.Tests.Support.Contexts;
using TemplateApp.Tests.Support.Hosts;
using Xunit;

namespace TemplateApp.Tests.Hosting;

public sealed class AccountClosureParticipationTests : IDisposable
{
#if (LABORATORIO)
    private static readonly BusName[] TasksListens =
    [
        new("Tasks", ClosureParticipation.HoldCommand, ClosureParticipation.Exchange),
        new("Tasks", ClosureParticipation.ReleaseCommand, ClosureParticipation.Exchange),
        new("Tasks", ClosureParticipation.UserDeleted, ClosureParticipation.UserEvents),
    ];

    private static readonly BusName[] TasksAnswers =
    [
        new("Tasks", ClosureParticipation.HeldReply, ClosureParticipation.Exchange),
        new("Tasks", ClosureParticipation.ReleasedReply, ClosureParticipation.Exchange),
    ];

    private static readonly HostFacts Monolith = new(["Auth", "Projects", "Users"], ["Projects"], [], []);
#endif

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

        Assert.Equal(["Monolith: TemplateApp.Tests.Support.Contexts no implementa IAccountClosureParticipant"], ClosureParticipation.MissingParticipants(without.Pair));
        Assert.Empty(ClosureParticipation.MissingParticipants(with.Pair));
    }
#if (LABORATORIO)

    [Fact]
    public async Task AContextInAnotherProcessWithRowsOfAnOwner_FailsWhenItDoesNotTakePartByTheBus()
    {
        IsolatedApi api = await StartAsync(configureTasks: ProbeDbContext.Register);

        Assert.Equal(
            [
                "Tasks: TemplateApp.Tests.Support.Contexts no está en AccountClosure:RemoteParticipants",
                "Tasks: TemplateApp.Tests.Support.Contexts no escucha users.hold-owner-data en users.closure-participants",
                "Tasks: TemplateApp.Tests.Support.Contexts no escucha users.release-owner-data en users.closure-participants",
                "Tasks: TemplateApp.Tests.Support.Contexts no publica users.owner-data-held en users.closure-participants",
                "Tasks: TemplateApp.Tests.Support.Contexts no publica users.owner-data-released en users.closure-participants",
                "Tasks: TemplateApp.Tests.Support.Contexts no escucha users.user-deleted en users.user-events",
            ],
            ClosureParticipation.MissingParticipants(api.Pair));
    }

    [Fact]
    public async Task TasksStopsTakingPart_WhenTheMonolithNoLongerDeclaresIt()
    {
        IsolatedApi api = await StartAsync(configure: services =>
            services.AddSingleton<IOptions<AccountClosureOptions>>(Options.Create(new AccountClosureOptions())));

        Assert.Equal(["Tasks: Tasks no está en AccountClosure:RemoteParticipants"], ClosureParticipation.MissingParticipants(api.Pair));
    }

    [Fact]
    public void ARemoteParticipant_ThatListensOnAnotherExchange_AnswersNothing_OrIgnoresTheDeletion_IsReported()
    {
        HostFacts complete = new(["Tasks"], [], TasksListens, TasksAnswers);
        HostFacts otherExchange = complete with { Subscriptions = [.. TasksListens.Select(s => s.Name == ClosureParticipation.HoldCommand ? s with { Exchange = "tasks.commands" } : s)] };
        HostFacts silent = complete with { Publications = [] };
        HostFacts keepsDeletedRows = complete with { Subscriptions = [.. TasksListens.Where(s => s.Name != ClosureParticipation.UserDeleted)] };

        Assert.Empty(ClosureParticipation.Missing(Monolith, complete, ["Tasks"]));
        Assert.Equal(["Tasks: Tasks no escucha users.hold-owner-data en users.closure-participants"], ClosureParticipation.Missing(Monolith, otherExchange, ["Tasks"]));
        Assert.Equal(
            ["Tasks: Tasks no publica users.owner-data-held en users.closure-participants", "Tasks: Tasks no publica users.owner-data-released en users.closure-participants"],
            ClosureParticipation.Missing(Monolith, silent, ["Tasks"]));
        Assert.Equal(["Tasks: Tasks no escucha users.user-deleted en users.user-events"], ClosureParticipation.Missing(Monolith, keepsDeletedRows, ["Tasks"]));
    }
#endif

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

#if (LABORATORIO)
    private async Task<IsolatedApi> StartAsync(Action<IServiceCollection>? configure = null, Action<IServiceCollection>? configureTasks = null)
    {
        IsolatedApi api = await IsolatedApi.StartAsync(_server, _rabbit.Uri, configure, configureTasks: configureTasks);
#else
    private async Task<IsolatedApi> StartAsync(Action<IServiceCollection>? configure = null)
    {
        IsolatedApi api = await IsolatedApi.StartAsync(_server, _rabbit.Uri, configure);
#endif
        _apis.Add(api);
        return api;
    }
}

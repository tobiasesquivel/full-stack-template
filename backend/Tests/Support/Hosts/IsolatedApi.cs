using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using TemplateApp.Infrastructure.Messaging;
using TemplateApp.Infrastructure.Messaging.Inbox;
using TemplateApp.Infrastructure.Messaging.Outbox;
using TemplateApp.Infrastructure.Persistence;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Rows;
using Xunit;

namespace TemplateApp.Tests.Support.Hosts;

internal sealed class IsolatedApi : IDisposable
{
    private readonly ApiHost _host;

    private IsolatedApi(string database, ApiHost host, FakeTimeProvider clock)
    {
        Database = database;
        _host = host;
        Clock = clock;
    }

    public string Database { get; }

    public FakeTimeProvider Clock { get; }

    public IServiceProvider Services => _host.Services;

    public IReadOnlyList<OutboxRelay> Relays => [.. Services.GetKeyedServices<OutboxRelay>(KeyedService.AnyKey)];

    public HttpClient CreateClient() => _host.CreateClient();

    public OutboxRelay RelayOf<TContext>()
        where TContext : DbContext =>
        Services.GetRequiredKeyedService<OutboxRelay>(typeof(TContext));

    public static async Task<IsolatedApi> StartAsync(
        string server,
        Action<IServiceCollection>? configure = null,
        IReadOnlyDictionary<string, string>? settings = null,
        bool kestrel = false) =>
        StartOn(
            new NpgsqlConnectionStringBuilder(await TestDatabases.CreateEmptyAsync(server)) { Pooling = false }.ConnectionString,
            configure,
            settings,
            kestrel);

    public static IsolatedApi StartOn(
        string database,
        Action<IServiceCollection>? configure = null,
        IReadOnlyDictionary<string, string>? settings = null,
        bool kestrel = false)
    {
        FakeTimeProvider clock = new(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        ApiHost host = new(
            database,
            settings ?? new Dictionary<string, string>(),
            services =>
            {
                services.AddSingleton<TimeProvider>(clock);
                configure?.Invoke(services);
            },
            kestrel);
        host.Start();
        return new IsolatedApi(database, host, clock);
    }

    public async Task<TestSession> SignUpAsync(string name)
    {
        TestSession session = new(CreateClient());
        await session.RegisterAsync(TestAccounts.UniqueName(name));
        return session;
    }

    public async Task PublishOutboxAsync<TContext>()
        where TContext : DbContext
    {
        OutboxRelay relay = RelayOf<TContext>();
        while (await relay.RunOnceAsync(TestContext.Current.CancellationToken) > 0)
        {
        }
    }

    public async Task DrainAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while (true)
        {
            long inFlight = await ClosuresInFlightAsync();
            int published = 0;
            foreach (OutboxRelay relay in Relays)
                published += await relay.RunOnceAsync(ct);
            if (inFlight == 0 && published == 0 && await UndeliveredAsync() == 0)
                return;

            Assert.True(DateTime.UtcNow < deadline, "The outboxes did not settle in 60 s: a message is pending, some consumer never took it or a closure is still in flight.");
            if (published == 0)
                await Task.Delay(100, ct);
        }
    }

    public Task<long> ClosuresInFlightAsync() =>
        Services.CountAsync(
            $"""
            SELECT (SELECT count(*) FROM users."AccountClosureSagas" WHERE "State" NOT IN ('Completed', 'Rejected'))
                 + (SELECT count(*) FROM wolverine.wolverine_outgoing_envelopes)
                 + (SELECT count(*) FROM wolverine.wolverine_incoming_envelopes WHERE status = 'Incoming') AS "Value"
            """);

    public Task<long> UndeliveredAsync() =>
#if (LABORATORIO)
        Services.CountAsync(FormattableStringFactory.Create(
            $$"""
            WITH expected("Type", "Consumer") AS (VALUES
                ('tasks.task-created', 'projects.task-counters'),
                ('tasks.task-completed', 'projects.task-counters'),
                ('tasks.task-reopened', 'projects.task-counters'),
                ('tasks.task-deleted', 'projects.task-counters')),
            outbox AS ({{UnionOf<OutboxMessage>("\"MessageId\", \"Type\", \"ProcessedAt\"")}}),
            inbox AS ({{UnionOf<InboxMessage>("\"MessageId\", \"Consumer\"")}})
            SELECT count(*) AS "Value" FROM outbox AS o
            WHERE o."ProcessedAt" IS NULL
               OR EXISTS (
                   SELECT 1 FROM expected AS e
                   WHERE e."Type" = o."Type"
                     AND NOT EXISTS (SELECT 1 FROM inbox AS i WHERE i."MessageId" = o."MessageId" AND i."Consumer" = e."Consumer"))
            """));
#else
        Services.CountAsync(FormattableStringFactory.Create(
            $$"""
            WITH outbox AS ({{UnionOf<OutboxMessage>("\"ProcessedAt\"")}})
            SELECT count(*) AS "Value" FROM outbox AS o WHERE o."ProcessedAt" IS NULL
            """));
#endif

    private string UnionOf<TEntity>(string columns)
    {
        using IServiceScope scope = Services.CreateScope();
        IEnumerable<string> tables = scope.ServiceProvider.MigratedContexts()
            .Where(context => context.Model.FindEntityType(typeof(TEntity)) is not null)
            .Select(MappedTable.Of<TEntity>)
            .Distinct();

        return string.Join(" UNION ALL ", tables.Select(table => $"SELECT {columns} FROM {table}"));
    }

    public void Dispose() => _host.Dispose();
}

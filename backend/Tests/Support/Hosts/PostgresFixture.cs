using Npgsql;
using Testcontainers.PostgreSql;
using TemplateApp.Tests.Support.Hosts;
using Xunit;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace TemplateApp.Tests.Support.Hosts;

public sealed class PostgresFixture : IAsyncLifetime
{
    public const int MaxConnections = 300;

    private PostgreSqlContainer? _postgres;

    public string ConnectionString { get; private set; } = string.Empty;

    public async ValueTask InitializeAsync()
    {
        string? external = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION");
        if (!string.IsNullOrWhiteSpace(external))
        {
            ConnectionString = external;
            return;
        }

        _postgres = new PostgreSqlBuilder("postgres:18")
            .WithDatabase("templateapp_tests")
            .WithUsername("postgres")
            .WithPassword("postgres")
            .WithCommand(
                "-c", $"max_connections={MaxConnections}",
                "-c", "fsync=off",
                "-c", "synchronous_commit=off",
                "-c", "full_page_writes=off")
            .WithReuse(ReusedContainers.Enabled)
            .WithLabel(ReusedContainers.Label, "postgres")
            .Build();

        await _postgres.StartAsync();
        ConnectionString = _postgres.GetConnectionString();
        if (ReusedContainers.Enabled)
            await DropAbandonedDatabasesAsync(ConnectionString);
    }

    public async ValueTask DisposeAsync()
    {
        if (_postgres is not null && !ReusedContainers.Enabled)
            await _postgres.DisposeAsync();
    }

    private static async Task DropAbandonedDatabasesAsync(string server)
    {
        NpgsqlConnectionStringBuilder admin = new(server) { Database = "postgres" };
        await using NpgsqlConnection connection = new(admin.ConnectionString);
        await connection.OpenAsync();

        List<string> abandoned = [];
        await using (NpgsqlCommand list = new(
            """
            SELECT datname FROM pg_database d
            WHERE NOT datistemplate
              AND datname NOT IN ('postgres', 'templateapp_tests')
              AND NOT EXISTS (SELECT 1 FROM pg_stat_activity a WHERE a.datid = d.oid)
              AND (pg_stat_file('base/' || d.oid || '/PG_VERSION')).modification < now() - interval '3 hours'
            """,
            connection))
        await using (NpgsqlDataReader reader = await list.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                abandoned.Add(reader.GetString(0));
        }

        foreach (string name in abandoned)
        {
            await using NpgsqlCommand drop = new($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", connection);
            await drop.ExecuteNonQueryAsync();
        }
    }
}

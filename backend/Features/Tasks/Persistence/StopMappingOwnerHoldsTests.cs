using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Rows;
using Xunit;

namespace TemplateApp.Features.Tasks.Persistence;

public sealed class StopMappingOwnerHoldsTests : IDisposable
{
    private const string LastMigrationThatUsedThem = "20261201003555_AddTaskVersion";

    private readonly string _server;
    private readonly List<IsolatedApi> _apis = [];

    public StopMappingOwnerHoldsTests(PostgresFixture postgres)
    {
        _server = postgres.ConnectionString;
    }

    [Fact]
    public async Task TheUpgrade_LeavesNoOwnerIdInTheTablesNobodyUsesAnymore()
    {
        IsolatedApi before = await IsolatedApi.StartAsync(_server);
        _apis.Add(before);
        using (IServiceScope scope = before.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<TasksDbContext>().GetService<IMigrator>().MigrateAsync(LastMigrationThatUsedThem, TestContext.Current.CancellationToken);
        await using (NpgsqlConnection connection = await TestDatabases.OpenAsync(before.Database))
        await using (NpgsqlCommand hold = new(
            """
            INSERT INTO tasks."OwnerHolds" ("OwnerId", "ClosureId", "HeldAt") VALUES ('owner-upgrade', gen_random_uuid(), now());
            INSERT INTO tasks."ReleasedClosures" ("ClosureId", "OwnerId", "ReleasedAt") VALUES (gen_random_uuid(), 'owner-upgrade', now());
            """,
            connection))
            Assert.Equal(2, await hold.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));

        IsolatedApi after = IsolatedApi.StartOn(before.Database);
        _apis.Add(after);

        Assert.Equal(0, await after.Services.CountAsync(
            $"""SELECT (SELECT count(*) FROM tasks."OwnerHolds") + (SELECT count(*) FROM tasks."ReleasedClosures") AS "Value" """));
    }

    public void Dispose()
    {
        foreach (IsolatedApi api in _apis)
            api.Dispose();
    }
}

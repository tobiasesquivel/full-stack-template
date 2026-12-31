using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TemplateApp.Features.Auth.Persistence;
using TemplateApp.Infrastructure.Persistence.Initialization;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Rows;
using Xunit;

namespace TemplateApp.Features.Auth.RegisterUser;

public sealed class UniqueEmailMigrationTests
{
    private readonly string _server;

    public UniqueEmailMigrationTests(PostgresFixture postgres)
    {
        _server = postgres.ConnectionString;
    }

    [Fact]
    public async Task WithARepeatedEmail_TheStartupFailsWithoutTouchingTheAccounts_AndWorksOnceItIsFixed()
    {
        using IsolatedApi api = await IsolatedApi.StartAsync(_server);
        IServiceProvider services = api.Services;
        await UndoMigrationAsync(services);
        string email = $"{TestAccounts.UniqueName("alice")}@example.test";
        await AddAccountAsync(services, email);
        string repeated = await AddAccountAsync(services, email);

        for (int start = 0; start < 2; start++)
        {
            PostgresException failure = await Assert.ThrowsAsync<PostgresException>(
                () => DatabaseInitializer.InitializeAsync(services, TestContext.Current.CancellationToken));
            Assert.Equal(PostgresErrorCodes.UniqueViolation, failure.SqlState);
        }

        Assert.Equal(2L, await AccountsWithAsync(services, email));

        await ExecuteAsync(services, $"""DELETE FROM auth."AspNetUsers" WHERE "Id" = {repeated}""");
        await DatabaseInitializer.InitializeAsync(services, TestContext.Current.CancellationToken);

        Assert.Equal(1L, await services.CountAsync(
            $"""
            SELECT count(*) AS "Value" FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid
            WHERE c.relname = {AccountUniqueness.EmailIndex} AND i.indisunique AND i.indisvalid
            """));
        await Assert.ThrowsAsync<DbUpdateException>(() => AddAccountAsync(services, email));
    }

    private static async Task UndoMigrationAsync(IServiceProvider services)
    {
        await ExecuteAsync(services, $"""DROP INDEX auth."UniqueEmailIndex" """);
        await ExecuteAsync(services, $"""DELETE FROM auth."__EFMigrationsHistory" WHERE "MigrationId" LIKE '%\_AddUniqueEmailIndex'""");
    }

    private static async Task<string> AddAccountAsync(IServiceProvider services, string email)
    {
        using IServiceScope scope = services.CreateScope();
        AuthDbContext db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        string userName = TestAccounts.UniqueName("account");
        AppIdentityUser account = new()
        {
            UserName = userName,
            NormalizedUserName = userName.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
        };
        db.Users.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    private static Task<long> AccountsWithAsync(IServiceProvider services, string email) =>
        services.CountAsync($"""SELECT count(*) AS "Value" FROM auth."AspNetUsers" WHERE "Email" = {email}""");

    private static async Task ExecuteAsync(IServiceProvider services, FormattableString sql)
    {
        using IServiceScope scope = services.CreateScope();
        AuthDbContext db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        Assert.NotEqual(0, await db.Database.ExecuteSqlAsync(sql));
    }
}

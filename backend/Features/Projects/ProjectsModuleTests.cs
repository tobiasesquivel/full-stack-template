using System.Net;
using System.Transactions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TemplateApp.Features.Projects.Contracts;
using TemplateApp.Infrastructure.Persistence.Transactions;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Hosts;
using Xunit;

namespace TemplateApp.Features.Projects;

public sealed class ProjectsModuleTests : IClassFixture<ApiFixture>
{
    private readonly ApiFixture _fixture;
    private readonly string _database;

    public ProjectsModuleTests(ApiFixture fixture, PostgresFixture postgres)
    {
        _fixture = fixture;
        _database = postgres.ConnectionString;
    }

    [Fact]
    public async Task OwnProject_AnswersWhetherItIsArchived()
    {
        TestSession alice = await SignUpAsync("alice");
        string active = await alice.CreateProjectAsync("Activo");
        string archived = await alice.CreateProjectAsync("Archivado");
        int version = (await alice.ProjectAsync(archived)).GetProperty("version").GetInt32();
        SessionResponse archive = await alice.SendAsync(HttpMethod.Put, $"api/v1/projects/{archived}", new { name = "Archivado", isArchived = true, version });
        archive.Payload?.Dispose();
        Assert.Equal(HttpStatusCode.OK, archive.Status);

        Assert.Equal(new ProjectAssignmentDetails(IsArchived: false), await LockAsync(alice.AuthId, active));
        Assert.Equal(new ProjectAssignmentDetails(IsArchived: true), await LockAsync(alice.AuthId, archived));
    }

    [Fact]
    public async Task ForeignOrUnknownProject_IsNotAssignable()
    {
        TestSession alice = await SignUpAsync("alice");
        TestSession bob = await SignUpAsync("bob");
        string bobs = await bob.CreateProjectAsync("De Bob");

        Assert.Null(await LockAsync(alice.AuthId, bobs));
        Assert.Null(await LockAsync(alice.AuthId, Guid.NewGuid().ToString()));
    }

    [Fact]
    public async Task TheProject_CannotChangeUntilTheTransactionThatAskedForItEnds()
    {
        TestSession alice = await SignUpAsync("alice");
        string project = await alice.CreateProjectAsync("Casa");

        using (TransactionScope transaction = CrossContextTransaction.Begin())
        {
            await using AsyncServiceScope scope = _fixture.Services.CreateAsyncScope();
            Assert.NotNull(await scope.ServiceProvider.GetRequiredService<IProjectsModule>()
                .LockAssignableAsync(alice.AuthId, Guid.Parse(project), TestContext.Current.CancellationToken));

            Assert.False(await CanLockForUpdateAsync(project), "Another transaction could archive the project before the task that uses it was saved.");
            transaction.Complete();
        }

        Assert.True(await CanLockForUpdateAsync(project));
    }

    [Fact]
    public async Task OutsideATransaction_Throws_BecauseTheLockWouldNotLast()
    {
        await using AsyncServiceScope scope = _fixture.Services.CreateAsyncScope();
        IProjectsModule projects = scope.ServiceProvider.GetRequiredService<IProjectsModule>();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            projects.LockAssignableAsync("owner", Guid.NewGuid(), TestContext.Current.CancellationToken));
    }

    private async Task<TestSession> SignUpAsync(string name)
    {
        TestSession session = new(_fixture.CreateClient());
        await session.RegisterAsync(TestAccounts.UniqueName(name));
        return session;
    }

    private async Task<ProjectAssignmentDetails?> LockAsync(string ownerId, string projectId)
    {
        await using AsyncServiceScope scope = _fixture.Services.CreateAsyncScope();
        using TransactionScope transaction = CrossContextTransaction.Begin();
        ProjectAssignmentDetails? project = await scope.ServiceProvider.GetRequiredService<IProjectsModule>()
            .LockAssignableAsync(ownerId, Guid.Parse(projectId), TestContext.Current.CancellationToken);
        transaction.Complete();
        return project;
    }

    private async Task<bool> CanLockForUpdateAsync(string projectId)
    {
        using TransactionScope outside = new(TransactionScopeOption.Suppress, TransactionScopeAsyncFlowOption.Enabled);
        await using NpgsqlConnection connection = await TestDatabases.OpenAsync(_database);
        await using NpgsqlCommand skipLocked = new("""SELECT count(*) FROM (SELECT 1 FROM projects."Projects" WHERE "Id" = $1 FOR NO KEY UPDATE SKIP LOCKED) AS free""", connection);
        skipLocked.Parameters.Add(new NpgsqlParameter { Value = Guid.Parse(projectId) });
        return (long)(await skipLocked.ExecuteScalarAsync(TestContext.Current.CancellationToken))! == 1;
    }
}

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Features.Tasks.Domain;
using TemplateApp.Features.Tasks.Persistence;
using TemplateApp.Tests.Support;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Faults;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Rows;
using Xunit;

namespace TemplateApp.Features.Tasks.DeleteOwnedTasks;

public sealed class DeleteOwnedTasksTests : IClassFixture<ApiFixture>
{
    private readonly ApiFixture _fixture;
    private readonly string _database;

    public DeleteOwnedTasksTests(ApiFixture fixture, PostgresFixture postgres)
    {
        _fixture = fixture;
        _database = postgres.ConnectionString;
    }

    [Fact]
    public async Task DeletesOnlyTheOwnersTasks_AndASecondDeletionChangesNothing()
    {
        TestSession alice = new(_fixture.CreateClient());
        await alice.RegisterAsync(TestAccounts.UniqueName("alice"));
        TestSession bob = new(_fixture.CreateClient());
        await bob.RegisterAsync(TestAccounts.UniqueName("bob"));
        await alice.CreateTaskAsync("De Alice");
        await bob.CreateTaskAsync("De Bob");

        await _fixture.Services.EraseTasksOfAsync(alice.AuthId);
        await _fixture.Services.EraseTasksOfAsync(alice.AuthId);

        Assert.Equal(0, await CountAsync(alice));
        Assert.Equal(1, await CountAsync(bob));
    }

    [Fact]
    public async Task TheAuditNamesTheSystem_BecauseTheAccountClosureDeletesTheTasks()
    {
        TestSession alice = new(_fixture.CreateClient());
        await alice.RegisterAsync(TestAccounts.UniqueName("alice"));
        string id = await alice.CreateTaskAsync("Auditada");

        await _fixture.Services.EraseTasksOfAsync(alice.AuthId);

        AuditRow row = (await _fixture.Services.AuditEntriesAsync(id)).Last();
        Assert.Equal(("Deleted", "system", null), (row.Operation, row.ActorKind, row.ActorId));
    }

    [Fact]
    public async Task ATaskCreatedWhileTheDeletionWaits_IsDeletedToo()
    {
        TestSession alice = new(_fixture.CreateClient());
        await alice.RegisterAsync(TestAccounts.UniqueName("alice"));
        await alice.CreateTaskAsync("Antes");
        Guid late = Guid.NewGuid();
        await using HeldOwnerLock create = await HeldOwnerLock.SharedAsync(_database, alice.AuthId);
        await create.ExecuteAsync(
            """INSERT INTO tasks."TaskItems" ("Id", "OwnerId", "Title", "CreatedAt") VALUES ($1, $2, 'En carrera', now())""",
            late,
            alice.AuthId);

        Task deletion = _fixture.Services.EraseTasksOfAsync(alice.AuthId);
        bool waited = await create.BlocksAsync(deletion);
        await create.CommitAsync();
        await deletion;

        Assert.True(waited, "The deletion did not wait for the task being created.");
        Assert.Equal(0, (await _fixture.OwnedRowsAsync(alice.AuthId))["tasks.TaskItems"]);
        Assert.Equal("tasks.task-deleted", (await _fixture.Services.OutboxRowsAsync(late.ToString())).Last().Type);
    }

    [Fact]
    public async Task ATaskCreatedWhileTheDeletionRuns_WaitsForIt_AndIsRejected()
    {
        PauseBeforeSaving<TaskItem> pause = new(EntityState.Deleted);
        HttpClient client = _fixture.CreateIsolatedClient(
            collection => collection.ConfigureDbContext<TasksDbContext>((_, options) => options.AddInterceptors(pause)),
            out IServiceProvider services);
        TestSession alice = new(client);
        await alice.RegisterAsync(TestAccounts.UniqueName("alice"));
        await alice.CreateTaskAsync("Antes");

        Task deletion = services.EraseTasksOfAsync(alice.AuthId);
        await pause.Reached.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Task<SessionResponse> create = alice.SendAsync(HttpMethod.Post, "api/v1/tasks", new { title = "En carrera" });
        bool waited = await HeldOwnerLock.SomeoneWaitsAsync(_database, alice.AuthId, create);
        pause.Release();
        await deletion;
        SessionResponse rejected = await create;

        Assert.True(waited, "POST /tasks did not wait for the running deletion: DeleteOwnedTasks let the owner lock go before saving.");
        ProblemAssert.Problem(rejected, HttpStatusCode.Unauthorized, "Task.OwnerDeleted");
        Assert.Equal(0, (await services.OwnedRowsAsync(alice.AuthId))["tasks.TaskItems"]);
    }

    private static async Task<int> CountAsync(TestSession session)
    {
        SessionResponse list = await session.SendAsync(HttpMethod.Get, "api/v1/tasks", csrf: false);
        Assert.Equal(HttpStatusCode.OK, list.Status);
        Assert.NotNull(list.Payload);
        using (list.Payload)
            return list.Payload.RootElement.GetProperty("items").GetArrayLength();
    }
}

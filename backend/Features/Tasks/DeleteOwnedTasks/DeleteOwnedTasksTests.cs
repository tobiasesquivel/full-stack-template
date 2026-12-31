using System.Net;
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

    private static async Task<int> CountAsync(TestSession session)
    {
        SessionResponse list = await session.SendAsync(HttpMethod.Get, "api/v1/tasks", csrf: false);
        Assert.Equal(HttpStatusCode.OK, list.Status);
        Assert.NotNull(list.Payload);
        using (list.Payload)
            return list.Payload.RootElement.GetProperty("items").GetArrayLength();
    }
}

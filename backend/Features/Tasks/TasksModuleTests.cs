using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Features.Tasks.Contracts;
using TemplateApp.Tests.Support;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Rows;
using Xunit;

namespace TemplateApp.Features.Tasks;

public sealed class TasksModuleTests : IDisposable
{
    private readonly string _server;
    private IsolatedApi? _api;

    public TasksModuleTests(PostgresFixture postgres)
    {
        _server = postgres.ConnectionString;
    }

    [Fact]
    public async Task TheSnapshot_CountsEveryProjectWithTasks_AndListsEveryEventOfTheOutbox()
    {
        _api = await IsolatedApi.StartAsync(_server);
        TestSession alice = await _api.SignUpAsync("alice");
        string busy = await alice.CreateProjectAsync("Con tareas");
        await alice.CreateProjectAsync("Sin tareas");
        await alice.CreateTaskAsync("Abierta", busy);
        string done = await alice.CreateTaskAsync("Hecha", busy);
        await TaskCounterScenario.SetCompletedAsync(alice, done, true);
        await alice.CreateTaskAsync("Suelta");

        await using AsyncServiceScope scope = _api.Services.CreateAsyncScope();
        TaskCountsDetails snapshot = await scope.ServiceProvider.GetRequiredService<ITasksModule>()
            .SnapshotTaskCountsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new ProjectTaskCountDetails(Guid.Parse(busy), 2, 1), Assert.Single(snapshot.Counts));
        Assert.Equal(4, snapshot.CountedMessageIds.Count);
        Assert.Equal(
            (await _api.Services.AllOutboxRowsAsync()).Select(row => row.MessageId).Order(),
            snapshot.CountedMessageIds.Order());
    }

    public void Dispose() => _api?.Dispose();
}

using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TemplateApp.Features.Tasks.Contracts;
using TemplateApp.Features.Tasks.Persistence;
using TemplateApp.Tests.Messaging;
using TemplateApp.Tests.Support;
using TemplateApp.Tests.Support.Bus;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Rows;
using Xunit;

namespace TemplateApp.Features.Projects.RebuildTaskCounters;

public sealed class RebuildTaskCountersTests : IDisposable
{
    private readonly string _server;
    private readonly List<IsolatedApi> _apis = [];

    public RebuildTaskCountersTests(PostgresFixture postgres)
    {
        _server = postgres.ConnectionString;
    }

    [Fact]
    public async Task RebuildingFromScratch_GivesTheSameCounters()
    {
        IsolatedApi api = await StartAsync();
        await TaskCounterScenario.SeedAsync(api);
        await api.DrainAsync();
        List<TaskCounterRow> before = await api.Services.AllTaskCountersAsync();

        await ExecuteSqlAsync(api, """DELETE FROM projects."ProjectTaskCounters" """);
        Assert.Empty(await api.Services.AllTaskCountersAsync());
        await RebuildAsync(api);

        Assert.Equal(before, await api.Services.AllTaskCountersAsync());
        Assert.Equal(await api.Services.CountedTasksAsync(), before);
    }

    [Fact]
    public async Task EventsStillInTheOutbox_AreNotCountedTwice()
    {
        IsolatedApi api = await StartAsync();
        await TaskCounterScenario.SeedAsync(api);

        await RebuildAsync(api);
        await api.DrainAsync();

        Assert.Equal(await api.Services.CountedTasksAsync(), await api.Services.AllTaskCountersAsync());
    }

    [Fact]
    public async Task EventsAfterTheRebuild_AreCounted()
    {
        IsolatedApi api = await StartAsync();
        TestSession alice = await api.SignUpAsync("alice");
        string project = await alice.CreateProjectAsync("Casa");
        await alice.CreateTaskAsync("Antes", project);
        await RebuildAsync(api);

        await alice.CreateTaskAsync("Después", project);
        await api.DrainAsync();

        Assert.Equal((2, 0), await api.Services.TaskCountersAsync(project));
    }

    [Fact]
    public async Task AMessageAppliedBeforeTheRebuild_ArrivingAgainAfterIt_IsNotCountedTwice()
    {
        IsolatedApi api = await StartAsync();
        TestSession alice = await api.SignUpAsync("alice");
        string project = await alice.CreateProjectAsync("Casa");
        await alice.CreateTaskAsync("Comprar pan", project);
        await api.DrainAsync();
        OutboxRow applied = Assert.Single(await api.Services.AllOutboxRowsAsync());
        await RebuildAsync(api);

        TaskCreatedInfo created = JsonSerializer.Deserialize<TaskCreatedInfo>(applied.Payload, JsonSerializerOptions.Web)!;
        await api.PublishAsync(applied.MessageId, created);
        await api.UntilHandledAsync();

        Assert.Equal((1, 0), await api.Services.TaskCountersAsync(project));
    }

    [Fact]
    public async Task AnEventWaitingInTheQueue_DuringARebuild_IsNotCountedTwice()
    {
        IsolatedApi api = await StartAsync();
        TestSession alice = await api.SignUpAsync("alice");
        string project = await alice.CreateProjectAsync("Casa");
        await QueueListener.StopAsync(api);
        await alice.CreateTaskAsync("En la cola", project);
        await api.PublishOutboxAsync<TasksDbContext>();
        Assert.Equal(1, await api.QueuedAsync());

        await RebuildAsync(api);
        Assert.Equal((1, 0), await api.Services.TaskCountersAsync(project));
        await QueueListener.StartAsync(api);
        await alice.CreateTaskAsync("Después, en la misma cola", project);
        await api.DrainAsync();

        Assert.Equal((2, 0), await api.Services.TaskCountersAsync(project));
    }

    [Fact]
    public async Task OnStartup_AProjectWithoutCounters_GetsThemFromTasks()
    {
        IsolatedApi first = await StartAsync();
        TestSession alice = await first.SignUpAsync("alice");
        string project = await alice.CreateProjectAsync("Casa");
        await alice.CreateTaskAsync("Abierta", project);
        await first.DrainAsync();
        await ExecuteSqlAsync(first, """DELETE FROM projects."ProjectTaskCounters" """);

        IsolatedApi second = IsolatedApi.StartOn(first.Database);
        _apis.Add(second);

        (int, int)? counters = null;
        for (int attempt = 0; attempt < 100 && counters is null; attempt++)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
            counters = await second.Services.TaskCountersAsync(project);
        }

        Assert.Equal((1, 0), counters);
    }

    public void Dispose()
    {
        foreach (IsolatedApi api in _apis)
            api.Dispose();
    }

    private static async Task RebuildAsync(IsolatedApi api)
    {
        await using AsyncServiceScope scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<RebuildTaskCounters>().ExecuteAsync(TestContext.Current.CancellationToken);
    }

    private static async Task ExecuteSqlAsync(IsolatedApi api, string sql)
    {
        await using NpgsqlConnection connection = await TestDatabases.OpenAsync(api.Database);
        await using NpgsqlCommand command = new(sql, connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private async Task<IsolatedApi> StartAsync()
    {
        IsolatedApi api = await IsolatedApi.StartAsync(_server);
        _apis.Add(api);
        return api;
    }
}

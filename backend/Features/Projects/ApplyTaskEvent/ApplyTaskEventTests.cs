using System.Net;
using Microsoft.EntityFrameworkCore;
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

namespace TemplateApp.Features.Projects.ApplyTaskEvent;

public sealed class ApplyTaskEventTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);

    private readonly string _server;
    private readonly List<IsolatedApi> _apis = [];

    public ApplyTaskEventTests(PostgresFixture postgres)
    {
        _server = postgres.ConnectionString;
    }

    [Fact]
    public async Task TheRelay_CarriesEachTaskEvent_IntoTheProjectCounters()
    {
        IsolatedApi api = await StartAsync();
        TestSession alice = await api.SignUpAsync("alice");
        string project = await alice.CreateProjectAsync("Casa");
        await alice.CreateTaskAsync("Abierta", project);
        string done = await alice.CreateTaskAsync("Hecha", project);
        string gone = await alice.CreateTaskAsync("Borrada", project);
        await TaskCounterScenario.SetCompletedAsync(alice, done, true);
        await TaskCounterScenario.SetCompletedAsync(alice, gone, true);
        SessionResponse deleted = await alice.SendAsync(HttpMethod.Delete, $"api/v1/tasks/{gone}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.Status);
        await alice.CreateTaskAsync("Suelta");

        Assert.Equal((0, 0), await CountersAsync(api, project));
        await api.DrainAsync();

        Assert.Equal((2, 1), await CountersAsync(api, project));
        Assert.Equal(await api.Services.CountedTasksAsync(), await api.Services.AllTaskCountersAsync());
    }

    [Fact]
    public async Task ADuplicateDelivery_CountsOnce()
    {
        FailOnceMarkingProcessed failure = new();
        IsolatedApi api = await StartAsync(services => services.ConfigureDbContext<TasksDbContext>((_, options) => options.AddInterceptors(failure)));
        TestSession alice = await api.SignUpAsync("alice");
        string project = await alice.CreateProjectAsync("Casa");
        await alice.CreateTaskAsync("Comprar pan", project);

        await Assert.ThrowsAsync<InvalidOperationException>(() => api.RelayOf<TasksDbContext>().RunOnceAsync(TestContext.Current.CancellationToken));
        Assert.Equal((1, 0), await Eventually.Async(() => CountersAsync(api, project), counters => counters == (1, 0), TimeSpan.FromSeconds(30)));
        await api.DrainAsync();

        Assert.Equal((1, 0), await CountersAsync(api, project));
        Assert.Equal(1, await InboxRowsAsync(api));
    }

    [Fact]
    public async Task TheSameMessageTwice_CountsOnce()
    {
        IsolatedApi api = await StartAsync();
        TestSession alice = await api.SignUpAsync("alice");
        string project = await alice.CreateProjectAsync("Casa");
        Guid message = Guid.NewGuid();

        await api.PublishAsync(message, Created(project));
        await api.PublishAsync(message, Created(project));
        await api.UntilHandledAsync();

        Assert.Equal((1, 0), await CountersAsync(api, project));
    }

    [Fact]
    public async Task EventsOutOfOrder_EndInTheSameCounters()
    {
        IsolatedApi api = await StartAsync();
        TestSession alice = await api.SignUpAsync("alice");
        string project = await alice.CreateProjectAsync("Casa");

        await api.PublishAsync(Guid.NewGuid(), new TaskDeletedInfo(Guid.NewGuid(), "owner", Guid.Parse(project), WasCompleted: true));
        await api.UntilHandledAsync();
        Assert.Equal((-1, -1), await CountersAsync(api, project));
        await api.PublishAsync(Guid.NewGuid(), new TaskCompletedInfo(Guid.NewGuid(), "owner", Guid.Parse(project), DateTimeOffset.UtcNow));
        await api.PublishAsync(Guid.NewGuid(), Created(project));
        await api.UntilHandledAsync();

        Assert.Equal((0, 0), await CountersAsync(api, project));
    }

    [Fact]
    public async Task AnEventForAnUnknownProject_HasNoEffect()
    {
        IsolatedApi api = await StartAsync();
        string unknown = Guid.NewGuid().ToString();
        Guid message = Guid.NewGuid();

        await api.PublishAsync(message, Created(unknown));
        await api.UntilHandledAsync();

        Assert.Equal(1, await InboxRowsAsync(api, message));
        Assert.Null(await api.Services.TaskCountersAsync(unknown));
    }

    [Fact]
    public async Task WhileTheCountersAreRebuilt_AnEventWaits_AndCountsOnceAfterwards()
    {
        IsolatedApi api = await StartAsync();
        TestSession alice = await api.SignUpAsync("alice");
        string project = await alice.CreateProjectAsync("Casa");
        Guid message = Guid.NewGuid();

        await using (NpgsqlConnection rebuild = await TestDatabases.OpenAsync(api.Database))
        {
            await using NpgsqlTransaction transaction = await rebuild.BeginTransactionAsync(TestContext.Current.CancellationToken);
            await using NpgsqlCommand exclusive = new("SELECT pg_advisory_xact_lock(7164253024)", rebuild, transaction);
            await exclusive.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

            await api.PublishAsync(message, Created(project));
            await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

            Assert.Equal((0, 0), await CountersAsync(api, project));
            Assert.Equal(0, await InboxRowsAsync(api, message));
            await transaction.CommitAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(1, await Eventually.Async(() => InboxRowsAsync(api, message), rows => rows == 1, Wait));
        Assert.Equal((1, 0), await CountersAsync(api, project));
    }

    [Fact]
    public async Task WithTheConsumerStoppedForADay_TheEventWaitsInTheQueue_AndCountsWhenItReturns()
    {
        IsolatedApi api = await StartAsync();
        TestSession alice = await api.SignUpAsync("alice");
        string project = await alice.CreateProjectAsync("Casa");
        string task = await alice.CreateTaskAsync("Comprar pan", project);
        await QueueListener.StopAsync(api);

        await api.PublishOutboxAsync<TasksDbContext>();
        api.Clock.Advance(TimeSpan.FromDays(1));
        await api.PublishOutboxAsync<TasksDbContext>();

        OutboxRow published = Assert.Single(await api.Services.OutboxRowsAsync(task));
        Assert.Equal((0, null), (published.Attempts, published.FailedAt));
        Assert.NotNull(published.ProcessedAt);
        Assert.Equal((0, 0), await CountersAsync(api, project));

        await QueueListener.StartAsync(api);
        await api.DrainAsync();

        Assert.Equal((1, 0), await CountersAsync(api, project));
    }

    public void Dispose()
    {
        foreach (IsolatedApi api in _apis)
            api.Dispose();
    }

    private static TaskCreatedInfo Created(string projectId) =>
        new(Guid.NewGuid(), "owner", Guid.Parse(projectId), DateTimeOffset.UtcNow);

    private static async Task<(int Tasks, int Completed)> CountersAsync(IsolatedApi api, string projectId) =>
        await api.Services.TaskCountersAsync(projectId) ?? throw new InvalidOperationException($"Project {projectId} has no task counters.");

    private static Task<long> InboxRowsAsync(IsolatedApi api) =>
        api.Services.CountAsync($"""SELECT count(*) AS "Value" FROM projects."InboxMessages" """);

    private static Task<long> InboxRowsAsync(IsolatedApi api, Guid messageId) =>
        api.Services.CountAsync($"""SELECT count(*) AS "Value" FROM projects."InboxMessages" WHERE "MessageId" = {messageId}""");

    private async Task<IsolatedApi> StartAsync(Action<IServiceCollection>? configure = null)
    {
        IsolatedApi api = await IsolatedApi.StartAsync(_server, configure);
        _apis.Add(api);
        return api;
    }
}

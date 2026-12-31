using TemplateApp.Features.Tasks.Contracts;
using TemplateApp.Features.Tasks.Persistence;
using TemplateApp.Tests.Support;
using TemplateApp.Tests.Support.Bus;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Rows;
using Xunit;

namespace TemplateApp.Tests.Messaging;

public sealed class TaskEventConsumerTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);

    private readonly string _server;
    private readonly List<IsolatedApi> _apis = [];

    public TaskEventConsumerTests(PostgresFixture postgres)
    {
        _server = postgres.ConnectionString;
    }

    [Theory]
    [InlineData("99")]
    [InlineData("2147483648")]
    public async Task AnUnreadableEvent_IsDeadLettered_AtTheFirstAttempt(string version)
    {
        ConsumerScript script = new();
        IsolatedApi api = await StartAsync(script);
        string project = await ProjectAsync(api);

        await api.PublishAsync(Guid.NewGuid(), Created(project), version);

        string? dead = await Eventually.Async(api.DeadLettersAsync, letters => letters is not null, Wait);
        Assert.Equal("tasks.task-created:TemplateApp.Infrastructure.Messaging.Bus.UnreadableMessageException", dead);
        Assert.Empty(script.Calls);
        Assert.Equal((0, 0), await api.Services.TaskCountersAsync(project));
    }

    [Fact]
    public async Task ATransientFailure_IsRetriedPastTheDefaultAttempts_AndCountsOnce()
    {
        ConsumerScript script = new() { FailuresLeft = 3 };
        IsolatedApi api = await StartAsync(script);
        string project = await ProjectAsync(api);
        Guid message = Guid.NewGuid();

        await api.PublishAsync(message, Created(project));
        await api.UntilHandledAsync();

        Assert.Equal([message, message, message, message], script.Calls);
        Assert.Equal((1, 0), await api.Services.TaskCountersAsync(project));
        Assert.Null(await api.DeadLettersAsync());
    }

    [Fact]
    public async Task AConsumerThatStopsAfterItsEffect_GetsTheMessageAgain_AndCountsOnce()
    {
        ConsumerScript script = new() { FailuresAfterTheEffectLeft = 1 };
        IsolatedApi api = await StartAsync(script);
        string project = await ProjectAsync(api);
        Guid message = Guid.NewGuid();

        await api.PublishAsync(message, Created(project));
        await api.UntilHandledAsync();

        Assert.Equal([message, message], script.Calls);
        Assert.Equal((1, 0), await api.Services.TaskCountersAsync(project));
        Assert.Equal(1, await api.Services.CountAsync($"""SELECT count(*) AS "Value" FROM projects."InboxMessages" """));
    }

    [Fact]
    public async Task AnEventStillQueuedWhenTheProcessStops_IsConsumedByTheNextOne()
    {
        IsolatedApi first = await StartAsync(new ConsumerScript());
        TestSession alice = await first.SignUpAsync("alice");
        string project = await alice.CreateProjectAsync("Casa");
        await QueueListener.StopAsync(first);
        await alice.CreateTaskAsync("En la cola", project);
        await first.PublishOutboxAsync<TasksDbContext>();
        Assert.Equal(1, await first.QueuedAsync());
        first.Dispose();

        ConsumerScript script = new();
        IsolatedApi second = IsolatedApi.StartOn(first.Database, services => ScriptedTaskCreatedConsumer.Install(services, script));
        _apis.Add(second);
        await second.UntilHandledAsync();

        Assert.Single(script.Calls);
        Assert.Equal((1, 0), await second.Services.TaskCountersAsync(project));
    }

    public void Dispose()
    {
        foreach (IsolatedApi api in _apis)
            api.Dispose();
    }

    private static TaskCreatedInfo Created(string projectId) =>
        new(Guid.NewGuid(), "owner", Guid.Parse(projectId), DateTimeOffset.UtcNow);

    private static async Task<string> ProjectAsync(IsolatedApi api)
    {
        TestSession alice = await api.SignUpAsync("alice");
        return await alice.CreateProjectAsync("Casa");
    }

    private async Task<IsolatedApi> StartAsync(ConsumerScript script)
    {
        IsolatedApi api = await IsolatedApi.StartAsync(_server, services => ScriptedTaskCreatedConsumer.Install(services, script));
        _apis.Add(api);
        return api;
    }
}

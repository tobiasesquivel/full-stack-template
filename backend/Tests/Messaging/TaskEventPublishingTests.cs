using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TemplateApp.Features.Tasks.Persistence;
using TemplateApp.Tests.Support;
using TemplateApp.Tests.Support.Bus;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Rows;
using Wolverine.Runtime;
using Xunit;

namespace TemplateApp.Tests.Messaging;

public sealed class TaskEventPublishingTests : IDisposable
{
    private readonly string _server;
    private IsolatedApi? _api;

    public TaskEventPublishingTests(PostgresFixture postgres)
    {
        _server = postgres.ConnectionString;
    }

    [Fact]
    public async Task TheRelay_StoresTheEventInItsQueue_WithTheIdOfItsOutboxRow()
    {
        _api = await IsolatedApi.StartAsync(_server);
        TestSession alice = await _api.SignUpAsync("alice");
        string task = await alice.CreateTaskAsync("Comprar pan", await alice.CreateProjectAsync("Casa"));
        await QueueListener.StopAsync(_api);

        await _api.PublishOutboxAsync<TasksDbContext>();

        OutboxRow row = Assert.Single(await _api.Services.OutboxRowsAsync(task));
        Assert.Equal((0, null), (row.Attempts, row.FailedAt));
        Assert.NotNull(row.ProcessedAt);
        Assert.Equal(
            "tasks.task-created",
            await _api.Services.TextAsync($"""SELECT message_type AS "Value" FROM wolverine.wolverine_incoming_envelopes WHERE status = 'Incoming'"""));

        await QueueListener.StartAsync(_api);
        await _api.UntilHandledAsync();
        Assert.Equal(1, await _api.Services.CountAsync($"""SELECT count(*) AS "Value" FROM projects."InboxMessages" WHERE "MessageId" = {row.MessageId}"""));
    }

    [Fact]
    public async Task WhenTheQueueCannotStoreTheEvent_TheRelayKeepsItPending_WithoutSpendingAttempts_AndPublishesItLater()
    {
        _api = await IsolatedApi.StartAsync(_server);
        TestSession alice = await _api.SignUpAsync("alice");
        string project = await alice.CreateProjectAsync("Casa");
        string task = await alice.CreateTaskAsync("Comprar pan", project);

        await ExecuteAsync("ALTER TABLE wolverine.wolverine_incoming_envelopes RENAME TO unavailable_envelopes");
        for (int cycle = 0; cycle < 20; cycle++)
        {
            await _api.RelayOf<TasksDbContext>().RunOnceAsync(TestContext.Current.CancellationToken);
            _api.Clock.Advance(TimeSpan.FromMinutes(1));
        }

        OutboxRow pending = Assert.Single(await _api.Services.OutboxRowsAsync(task));
        Assert.Equal((0, null, null), (pending.Attempts, pending.ProcessedAt, pending.FailedAt));
        Assert.Contains("MessageStoreUnavailableException", pending.LastError, StringComparison.Ordinal);

        await ExecuteAsync("ALTER TABLE wolverine.unavailable_envelopes RENAME TO wolverine_incoming_envelopes");
        await _api.DrainAsync();
        OutboxRow published = Assert.Single(await _api.Services.OutboxRowsAsync(task));
        Assert.Equal(0, published.Attempts);
        Assert.NotNull(published.ProcessedAt);
        Assert.Equal((1, 0), await _api.Services.TaskCountersAsync(project));
    }

    [Fact]
    public async Task AMessageSavedForThisProcess_ThatNeverReachedItsQueue_IsDeliveredWithoutARestart()
    {
        _api = await IsolatedApi.StartAsync(_server, FastScheduledMessages.Install);
        TestSession alice = await _api.SignUpAsync("alice");
        string project = await alice.CreateProjectAsync("Casa");
        await QueueListener.StopAsync(_api);
        await alice.CreateTaskAsync("Comprar pan", project);
        await _api.PublishOutboxAsync<TasksDbContext>();
        await ExecuteAsync(
            """
            CREATE TABLE wolverine.never_queued AS SELECT * FROM wolverine.wolverine_incoming_envelopes WHERE status = 'Incoming';
            DELETE FROM wolverine.wolverine_incoming_envelopes WHERE status = 'Incoming';
            """);
        await QueueListener.StartAsync(_api);
        int thisProcess = _api.Services.GetRequiredService<IWolverineRuntime>().DurabilitySettings.AssignedNodeNumber;

        await ExecuteAsync(
            $"""
            INSERT INTO wolverine.wolverine_incoming_envelopes SELECT * FROM wolverine.never_queued;
            UPDATE wolverine.wolverine_incoming_envelopes SET owner_id = {thisProcess}, "timestamp" = now() - interval '10 minutes' WHERE status = 'Incoming';
            """);
        await _api.UntilHandledAsync();

        Assert.NotEqual(0, thisProcess);
        Assert.Equal((1, 0), await _api.Services.TaskCountersAsync(project));
    }

    public void Dispose() => _api?.Dispose();

    private async Task ExecuteAsync(string sql)
    {
        await using NpgsqlConnection connection = await TestDatabases.OpenAsync(_api!.Database);
        await using NpgsqlCommand command = new(sql, connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }
}

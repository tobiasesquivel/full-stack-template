using System.Net;
using System.Text.Json;
using RabbitMQ.Client;
using TemplateApp.Features.Tasks.HoldOwnerTasks;
using TemplateApp.Tests.Messaging;
using TemplateApp.Tests.Support;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Rows;
using Xunit;

namespace TemplateApp.Features.Tasks.ReleaseOwnerTasks;

public sealed class ReleaseOwnerTasksTests : IAsyncDisposable
{
    private const string Replies = "tests.closure-replies";

    private readonly string _server;
    private readonly RabbitMqFixture _rabbit;
    private readonly List<IsolatedApi> _apis = [];
    private readonly List<TaskEventsBroker> _brokers = [];

    public ReleaseOwnerTasksTests(PostgresFixture postgres, RabbitMqFixture rabbit)
    {
        _server = postgres.ConnectionString;
        _rabbit = rabbit;
    }

    [Fact]
    public async Task AReleaseCommand_ReleasesTheHold_AndRepliesOwnerTasksReleasedOnce()
    {
        (IsolatedApi api, TaskEventsBroker broker) = await StartAsync();
        TestSession alice = await api.SignUpAsync("alice");
        Guid closure = Guid.NewGuid();
        Guid held = Guid.NewGuid();
        Guid released = Guid.NewGuid();
        Guid again = Guid.NewGuid();
        await broker.PublishHoldCommandAsync(held, closure, alice.AuthId);
        await HoldOwnerTasksTests.AcceptedAsync(api, held);

        await broker.PublishReleaseCommandAsync(released, closure, alice.AuthId);
        await HoldOwnerTasksTests.AcceptedAsync(api, released);
        await broker.PublishReleaseCommandAsync(again, closure, alice.AuthId);
        await HoldOwnerTasksTests.AcceptedAsync(api, again);

        Assert.Equal(0, await HoldOwnerTasksTests.HoldsAsync(api, alice.AuthId, closure));
        Assert.Equal(1, await ReleasedEventsAsync(api, closure));
        await alice.CreateTaskAsync("Después de soltar");
    }

    [Fact]
    public async Task AnOldReleaseCommand_DoesNotReleaseTheHoldOfANewerClosure()
    {
        (IsolatedApi api, TaskEventsBroker broker) = await StartAsync();
        TestSession alice = await api.SignUpAsync("alice");
        Guid older = Guid.NewGuid();
        Guid newer = Guid.NewGuid();
        Guid requested = Guid.NewGuid();
        Guid rejected = Guid.NewGuid();
        await broker.PublishHoldCommandAsync(requested, newer, alice.AuthId);
        await HoldOwnerTasksTests.AcceptedAsync(api, requested);

        await broker.PublishReleaseCommandAsync(rejected, older, alice.AuthId);
        await HoldOwnerTasksTests.AcceptedAsync(api, rejected);

        Assert.Equal(1, await HoldOwnerTasksTests.HoldsAsync(api, alice.AuthId, newer));
        SessionResponse refused = await alice.SendAsync(HttpMethod.Post, "api/v1/tasks", new { title = "Sigue en cierre" });
        ProblemAssert.Problem(refused, HttpStatusCode.Conflict, "Task.OwnerClosing");
    }

    [Fact]
    public async Task AHoldThatArrivesAfterTheRelease_DoesNotHoldTheOwnerAgain()
    {
        (IsolatedApi api, TaskEventsBroker broker) = await StartAsync();
        TestSession alice = await api.SignUpAsync("alice");
        Guid closure = Guid.NewGuid();
        Guid held = Guid.NewGuid();
        Guid released = Guid.NewGuid();
        await broker.PublishHoldCommandAsync(held, closure, alice.AuthId);
        await HoldOwnerTasksTests.AcceptedAsync(api, held);
        await broker.PublishReleaseCommandAsync(released, closure, alice.AuthId);
        await HoldOwnerTasksTests.AcceptedAsync(api, released);

        await broker.PublishHoldCommandAsync(Guid.NewGuid(), closure, alice.AuthId);
        await HoldOwnerTasksTests.AcceptedAsync(api, await HoldOwnerTasksTests.MarkerAsync(broker));

        Assert.Equal(0, await HoldOwnerTasksTests.HoldsAsync(api, alice.AuthId, closure));
        await alice.CreateTaskAsync("El cierre ya se soltó");
    }

    [Fact]
    public async Task OnceTheOwnerIsDeleted_TheReleaseMarkIsErased_AndLateCommandsWriteNothing()
    {
        (IsolatedApi api, TaskEventsBroker broker) = await StartAsync();
        TestSession alice = await api.SignUpAsync("alice");
        Guid rejected = Guid.NewGuid();
        Guid held = Guid.NewGuid();
        Guid released = Guid.NewGuid();
        Guid deleted = Guid.NewGuid();
        await broker.PublishHoldCommandAsync(held, rejected, alice.AuthId);
        await HoldOwnerTasksTests.AcceptedAsync(api, held);
        await broker.PublishReleaseCommandAsync(released, rejected, alice.AuthId);
        await HoldOwnerTasksTests.AcceptedAsync(api, released);
        long marksBeforeTheDeletion = await MarksAsync(api, alice.AuthId);

        await broker.PublishUserDeletedAsync(deleted, alice.AuthId);
        Assert.Equal(1, await Eventually.Async(() => HoldOwnerTasksTests.InboxRowsAsync(api, deleted, "tasks.user-deletions"), rows => rows == 1, TimeSpan.FromSeconds(60)));
        long marksAfterTheDeletion = (await api.Pair.OwnedRowsAsync(alice.AuthId))["tasks.ReleasedClosures"];
        await broker.PublishReleaseCommandAsync(released, rejected, alice.AuthId);
        await broker.PublishHoldCommandAsync(Guid.NewGuid(), Guid.NewGuid(), alice.AuthId);
        await HoldOwnerTasksTests.AcceptedAsync(api, await HoldOwnerTasksTests.MarkerAsync(broker));

        Assert.Equal((1, 0), (marksBeforeTheDeletion, marksAfterTheDeletion));
        Assert.Equal(0, await MarksAsync(api, alice.AuthId));
        Assert.Equal(0, await api.Pair.Monolith.Services.CountAsync($"""SELECT count(*) AS "Value" FROM tasks."OwnerHolds" WHERE "OwnerId" = {alice.AuthId}"""));
    }

    [Fact]
    public async Task AReleaseForAClosureTasksDoesNotHold_StillAnswersReleased_EveryTimeItArrives()
    {
        (IsolatedApi api, TaskEventsBroker broker) = await StartAsync();
        await broker.ListenAsync(Replies, "users.closure-participants", "users.owner-data-released");
        TestSession alice = await api.SignUpAsync("alice");
        Guid closure = Guid.NewGuid();
        Guid release = Guid.NewGuid();

        await broker.PublishReleaseCommandAsync(release, closure, alice.AuthId);
        JsonElement first = await NextReplyAsync(broker);
        await broker.PublishReleaseCommandAsync(release, closure, alice.AuthId);
        JsonElement redelivered = await NextReplyAsync(broker);

        foreach (JsonElement reply in new[] { first, redelivered })
            Assert.Equal((closure, alice.AuthId, "Tasks"), (reply.GetProperty("closureId").GetGuid(), reply.GetProperty("userId").GetString(), reply.GetProperty("participant").GetString()));
        Assert.Equal(0, await ReleasedEventsAsync(api, closure));
        await alice.CreateTaskAsync("Nunca estuvo retenida");
    }

    public async ValueTask DisposeAsync()
    {
        foreach (TaskEventsBroker broker in _brokers)
            await broker.DisposeAsync();
        foreach (IsolatedApi api in _apis)
            api.Dispose();
    }

    private static async Task<JsonElement> NextReplyAsync(TaskEventsBroker broker)
    {
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while (DateTime.UtcNow < deadline)
        {
            if (await broker.TakeAsync(Replies) is BasicGetResult message)
            {
                using JsonDocument body = JsonDocument.Parse(message.Body);
                return body.RootElement.Clone();
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException("Tasks did not answer the release command in 60 s.");
    }

    private static Task<long> MarksAsync(IsolatedApi api, string ownerId) =>
        api.Pair.Monolith.Services.CountAsync($"""SELECT count(*) AS "Value" FROM tasks."ReleasedClosures" WHERE "OwnerId" = {ownerId}""");

    private static Task<long> ReleasedEventsAsync(IsolatedApi api, Guid closureId) =>
        api.Pair.Monolith.Services.CountAsync(
            $"""SELECT count(*) AS "Value" FROM tasks."OutboxMessages" WHERE "Type" = 'tasks.owner-tasks-released' AND "Payload"->>'closureId' = {closureId.ToString()}""");

    private async Task<(IsolatedApi Api, TaskEventsBroker Broker)> StartAsync()
    {
        IsolatedApi api = await IsolatedApi.StartAsync(_server, _rabbit.Uri);
        _apis.Add(api);
        TaskEventsBroker broker = await TaskEventsBroker.ConnectAsync(_rabbit, api.Prefix);
        _brokers.Add(broker);
        return (api, broker);
    }
}

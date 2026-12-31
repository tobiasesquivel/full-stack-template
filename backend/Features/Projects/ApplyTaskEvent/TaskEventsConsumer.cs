using ErrorOr;
using TemplateApp.Features.Projects.MessageNames;
using TemplateApp.Features.Tasks.Contracts;
using TemplateApp.Infrastructure.Messaging;
using TemplateApp.Infrastructure.Messaging.Bus;

namespace TemplateApp.Features.Projects.ApplyTaskEvent;

internal sealed class TaskEventsConsumer :
    IIntegrationEventHandler<TaskCreatedInfo>,
    IIntegrationEventHandler<TaskCompletedInfo>,
    IIntegrationEventHandler<TaskReopenedInfo>,
    IIntegrationEventHandler<TaskDeletedInfo>
{
    private readonly ApplyTaskEvent _slice;

    public TaskEventsConsumer(ApplyTaskEvent slice)
    {
        _slice = slice;
    }

    public Task HandleAsync(TaskCreatedInfo @event, EventContext context, CancellationToken ct) =>
        ApplyAsync(TaskEvents.Created, @event.ProjectId, new TaskCountersDelta(1, 0), context, ct);

    public Task HandleAsync(TaskCompletedInfo @event, EventContext context, CancellationToken ct) =>
        ApplyAsync(TaskEvents.Completed, @event.ProjectId, new TaskCountersDelta(0, 1), context, ct);

    public Task HandleAsync(TaskReopenedInfo @event, EventContext context, CancellationToken ct) =>
        ApplyAsync(TaskEvents.Reopened, @event.ProjectId, new TaskCountersDelta(0, -1), context, ct);

    public Task HandleAsync(TaskDeletedInfo @event, EventContext context, CancellationToken ct) =>
        ApplyAsync(TaskEvents.Deleted, @event.ProjectId, new TaskCountersDelta(-1, @event.WasCompleted ? -1 : 0), context, ct);

    private async Task ApplyAsync(string type, Guid? projectId, TaskCountersDelta delta, EventContext context, CancellationToken ct)
    {
        ErrorOr<Success> applied = await _slice.ExecuteAsync(type, projectId, delta, context, ct);
        if (applied.IsError)
            throw new ConsumerUnavailableException($"{type} {context.MessageId} waits: {applied.FirstError.Description}");
    }
}

using TemplateApp.Features.Tasks.Contracts;
using TemplateApp.Features.Tasks.Domain.Events;
using TemplateApp.Infrastructure.Messaging;
using TemplateApp.Infrastructure.Messaging.Bus;
using TemplateApp.Infrastructure.Messaging.Outbox;

namespace TemplateApp.Features.Tasks.PublishTaskEvents;

internal sealed class TaskEventPublisher :
    IEventHandler<TaskCreated>,
    IEventHandler<TaskCompleted>,
    IEventHandler<TaskReopened>,
    IEventHandler<TaskDeleted>
{
    private readonly IntegrationEventPublisher _bus;

    public TaskEventPublisher(IntegrationEventPublisher bus)
    {
        _bus = bus;
    }

    public Task HandleAsync(TaskCreated @event, EventContext context, CancellationToken ct) =>
        _bus.PublishAsync(new TaskCreatedInfo(@event.TaskId, @event.OwnerId, @event.ProjectId, @event.CreatedAt), context, ct);

    public Task HandleAsync(TaskCompleted @event, EventContext context, CancellationToken ct) =>
        _bus.PublishAsync(new TaskCompletedInfo(@event.TaskId, @event.OwnerId, @event.ProjectId, @event.CompletedAt), context, ct);

    public Task HandleAsync(TaskReopened @event, EventContext context, CancellationToken ct) =>
        _bus.PublishAsync(new TaskReopenedInfo(@event.TaskId, @event.OwnerId, @event.ProjectId, @event.ReopenedAt), context, ct);

    public Task HandleAsync(TaskDeleted @event, EventContext context, CancellationToken ct) =>
        _bus.PublishAsync(new TaskDeletedInfo(@event.TaskId, @event.OwnerId, @event.ProjectId, @event.WasCompleted), context, ct);
}

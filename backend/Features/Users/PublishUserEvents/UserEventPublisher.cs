using TemplateApp.Features.Users.Domain.Events;
using TemplateApp.Infrastructure.Messaging;
using TemplateApp.Infrastructure.Messaging.Bus;
using TemplateApp.Infrastructure.Messaging.Outbox;

namespace TemplateApp.Features.Users.PublishUserEvents;

internal sealed class UserEventPublisher : IEventHandler<UserDeleted>
{
    private readonly IntegrationEventPublisher _bus;

    public UserEventPublisher(IntegrationEventPublisher bus)
    {
        _bus = bus;
    }

    public Task HandleAsync(UserDeleted @event, EventContext context, CancellationToken ct) =>
        _bus.PublishAsync(new UserDeletedIntegrationEvent(@event.AuthId, @event.DeletedAt), context, ct);
}

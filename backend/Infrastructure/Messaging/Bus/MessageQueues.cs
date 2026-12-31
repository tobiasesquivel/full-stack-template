using TemplateApp.Infrastructure.Messaging.Sagas;

namespace TemplateApp.Infrastructure.Messaging.Bus;

internal sealed class MessageQueues
{
    private readonly Dictionary<string, (IntegrationEventType Message, string Queue)> _consumed;

    public MessageQueues(IEnumerable<IntegrationEventSubscription> subscriptions, IEnumerable<SagaSubscription> sagaMessages) =>
        _consumed = subscriptions.Select(subscription => (Message: subscription.Event, subscription.Queue))
            .Concat(sagaMessages.Select(subscription => (subscription.Message, subscription.Queue)))
            .ToDictionary(consumer => consumer.Message.Name, StringComparer.Ordinal);

    public string? Of(IntegrationEventType sent)
    {
        if (!_consumed.TryGetValue(sent.Name, out (IntegrationEventType Message, string Queue) consumer))
            return null;

        return consumer.Message == sent
            ? consumer.Queue
            : throw new InvalidOperationException(
                $"{sent.Name} is sent as {sent.ClrType.FullName} v{sent.Version} and consumed as {consumer.Message.ClrType.FullName} v{consumer.Message.Version}: both ends run in this process, so they must share the type in Contracts/ and the version, or the message never reaches its consumer.");
    }
}

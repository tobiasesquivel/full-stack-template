using TemplateApp.Infrastructure.Messaging.Bus;
using Xunit;

namespace TemplateApp.Tests.Messaging;

public sealed class MessageQueuesTests
{
    private static readonly IntegrationEventType Consumed = new(typeof(Paid), "billing.paid", 1);

    private readonly MessageQueues _queues = new([new IntegrationEventSubscription(Consumed, "orders.apply-paid")], []);

    [Fact]
    public void AMessage_GoesToTheQueueOfItsConsumer() =>
        Assert.Equal("orders.apply-paid", _queues.Of(Consumed));

    [Fact]
    public void AMessageWithoutAConsumer_HasNoQueue() =>
        Assert.Null(_queues.Of(new IntegrationEventType(typeof(PaidCopy), "billing.refunded", 1)));

    [Fact]
    public void AMessageSentWithATypeItsConsumerDoesNotRead_IsRejected()
    {
        InvalidOperationException rejected = Assert.Throws<InvalidOperationException>(() =>
            _queues.Of(new IntegrationEventType(typeof(PaidCopy), "billing.paid", 1)));

        Assert.Contains("billing.paid", rejected.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMessageSentWithAVersionItsConsumerDoesNotRead_IsRejected() =>
        Assert.Throws<InvalidOperationException>(() => _queues.Of(new IntegrationEventType(typeof(Paid), "billing.paid", 2)));

    private sealed record Paid(Guid Id);

    private sealed record PaidCopy(Guid Id);
}

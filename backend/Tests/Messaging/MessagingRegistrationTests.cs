using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Infrastructure.Messaging;
using TemplateApp.Infrastructure.Messaging.Bus;
using Xunit;

namespace TemplateApp.Tests.Messaging;

public sealed class MessagingRegistrationTests
{
    [Fact]
    public void ASecondHandlerForTheSameName_IsRejected()
    {
        ServiceCollection services = new();
        services.AddIntegrationEventHandler<Paid, PaidConsumer>("billing.paid", 1, "billing.events", "orders.apply-paid");

        InvalidOperationException rejected = Assert.Throws<InvalidOperationException>(() =>
            services.AddIntegrationEventHandler<PaidCopy, PaidCopyConsumer>("billing.paid", 1, "billing.events", "audits.record-paid"));

        Assert.Contains("billing.paid v1", rejected.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ASagaMessageForANameThatAlreadyHasAHandler_IsRejected()
    {
        ServiceCollection services = new();
        services.AddIntegrationEventHandler<Paid, PaidConsumer>("billing.paid", 1, "billing.events", "orders.apply-paid");

        Assert.Throws<InvalidOperationException>(() => services.AddSagaMessage<Paid>("billing.paid", 1, "billing.events", "users.account-closures"));
    }

    [Fact]
    public void TheSameTypeUnderAnotherName_IsRejected()
    {
        ServiceCollection services = new();
        services.AddSagaMessage<Paid>("billing.paid", 1, "billing.events", "users.account-closures");

        Assert.Throws<InvalidOperationException>(() =>
            services.AddIntegrationEventHandler<Paid, PaidConsumer>("billing.settled", 1, "billing.events", "orders.apply-paid"));
    }

    [Fact]
    public void AnotherVersionOfTheSameName_IsRejected_BecauseWolverineRegistersOneTypePerName()
    {
        ServiceCollection services = new();
        services.AddIntegrationEventHandler<Paid, PaidConsumer>("billing.paid", 1, "billing.events", "orders.apply-paid");

        Assert.Throws<InvalidOperationException>(() =>
            services.AddIntegrationEventHandler<PaidCopy, PaidCopyConsumer>("billing.paid", 2, "billing.events", "orders.apply-paid"));
    }

    [Fact]
    public void ConsumersOfDifferentNames_AreAccepted()
    {
        ServiceCollection services = new();
        services.AddIntegrationEventHandler<Paid, PaidConsumer>("billing.paid", 1, "billing.events", "orders.apply-paid");

        services.AddIntegrationEventHandler<PaidCopy, PaidCopyConsumer>("billing.refunded", 1, "billing.events", "orders.apply-refunded");

        Assert.Equal(2, services.Count(descriptor => descriptor.ImplementationInstance is IntegrationEventSubscription));
    }

    private sealed record Paid(Guid Id);

    private sealed record PaidCopy(Guid Id);

    private sealed class PaidConsumer : IIntegrationEventHandler<Paid>
    {
        public Task HandleAsync(Paid @event, EventContext context, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class PaidCopyConsumer : IIntegrationEventHandler<PaidCopy>
    {
        public Task HandleAsync(PaidCopy @event, EventContext context, CancellationToken ct) => Task.CompletedTask;
    }
}

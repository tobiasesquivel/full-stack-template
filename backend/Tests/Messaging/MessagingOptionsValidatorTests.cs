using TemplateApp.Infrastructure.Messaging;
using TemplateApp.Infrastructure.Messaging.Bus;
using Xunit;

namespace TemplateApp.Tests.Messaging;

public sealed class MessagingOptionsValidatorTests
{
    [Fact]
    public void ARetiredBinding_NeedsItsExchangeRoutingKeyAndQueue()
    {
        MessagingOptions complete = Options(new RetiredBinding("tasks.task-events", "tasks.owner-tasks-held", "users.account-closures"));
        MessagingOptions withoutQueue = Options(new RetiredBinding("tasks.task-events", "tasks.owner-tasks-held", " "));

        Assert.True(new MessagingOptionsValidator().Validate(null, complete).Succeeded);
        Assert.Equal(
            ["Messaging:RetiredBindings:0 needs Exchange, RoutingKey and Queue."],
            new MessagingOptionsValidator().Validate(null, withoutQueue).Failures);
    }

    private static MessagingOptions Options(RetiredBinding binding)
    {
        MessagingOptions options = new() { RabbitMqUri = new Uri("amqp://localhost:5672/") };
        options.RetiredBindings.Add(binding);
        return options;
    }
}

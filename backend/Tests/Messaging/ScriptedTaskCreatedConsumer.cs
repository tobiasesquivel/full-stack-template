using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Features.Projects.ApplyTaskEvent;
using TemplateApp.Features.Tasks.Contracts;
using TemplateApp.Infrastructure.Messaging;
using TemplateApp.Infrastructure.Messaging.Bus;

namespace TemplateApp.Tests.Messaging;

internal sealed class ScriptedTaskCreatedConsumer : IIntegrationEventHandler<TaskCreatedInfo>
{
    private readonly ConsumerScript _script;
    private readonly TaskEventsConsumer _real;

    public ScriptedTaskCreatedConsumer(ConsumerScript script, TaskEventsConsumer real)
    {
        _script = script;
        _real = real;
    }

    public static void Install(IServiceCollection services, ConsumerScript script) =>
        services.AddScoped<IIntegrationEventHandler<TaskCreatedInfo>>(provider =>
            new ScriptedTaskCreatedConsumer(script, new TaskEventsConsumer(provider.GetRequiredService<ApplyTaskEvent>())));

    public async Task HandleAsync(TaskCreatedInfo @event, EventContext context, CancellationToken ct)
    {
        _script.Called(context.MessageId);
        if (_script.FailuresLeft > 0)
        {
            _script.FailuresLeft--;
            throw new ConsumerUnavailableException("The test consumer is down.");
        }

        await _real.HandleAsync(@event, context, ct);
        if (_script.FailuresAfterTheEffectLeft > 0)
        {
            _script.FailuresAfterTheEffectLeft--;
            throw new ConsumerUnavailableException("The test consumer stopped after its effect and before confirming the message.");
        }
    }
}

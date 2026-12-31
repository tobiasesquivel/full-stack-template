using Microsoft.Extensions.Diagnostics.HealthChecks;
using TemplateApp.Infrastructure.Messaging.Sagas;
using Wolverine.Runtime;
using Wolverine.Transports;

namespace TemplateApp.Infrastructure.Messaging.Bus;

internal sealed class QueuesHealthCheck : IHealthCheck
{
    private readonly IWolverineRuntime _runtime;
    private readonly string[] _queues;

    public QueuesHealthCheck(IWolverineRuntime runtime, IEnumerable<IntegrationEventSubscription> subscriptions, IEnumerable<SagaSubscription> sagaMessages)
    {
        _runtime = runtime;
        _queues = [.. subscriptions.Select(subscription => subscription.Queue)
            .Concat(sagaMessages.Select(subscription => subscription.Queue))
            .Distinct(StringComparer.Ordinal)];
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        string[] stopped = [.. _queues.Where(queue => !Accepts(queue))];
        return Task.FromResult(stopped.Length == 0
            ? HealthCheckResult.Healthy()
            : new HealthCheckResult(context.Registration.FailureStatus, $"Queues that do not accept messages: {string.Join(", ", stopped)}"));
    }

    private bool Accepts(string queue) =>
        _runtime.Endpoints.AgentForLocalQueue(queue) is IListenerCircuit { Status: ListeningStatus.Accepting };
}

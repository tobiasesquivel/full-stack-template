using Wolverine;

namespace TemplateApp.Infrastructure.Messaging.Sagas;

internal sealed partial class SagaResumptions : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<SagaResumptions> _logger;

    public SagaResumptions(IServiceScopeFactory scopes, IHostApplicationLifetime lifetime, ILogger<SagaResumptions> logger)
    {
        _scopes = scopes;
        _lifetime = lifetime;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!await StartedAsync(stoppingToken))
            return;

        try
        {
            await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
            IMessageBus bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
            foreach (ISagaResumption resumption in scope.ServiceProvider.GetServices<ISagaResumption>())
            {
                foreach (object message in await resumption.PendingAsync(stoppingToken))
                    await bus.SendAsync(message);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            LogNotResumed(error);
        }
    }

    private async Task<bool> StartedAsync(CancellationToken stoppingToken)
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration onStarted = _lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        using CancellationTokenRegistration onStopping = stoppingToken.Register(() => started.TrySetCanceled(stoppingToken));
        try
        {
            await started.Task;
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not resume the sagas saved by an earlier version at startup; they are tried again on the next start")]
    private partial void LogNotResumed(Exception error);
}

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

        IReadOnlyList<object> pending;
        await using (AsyncServiceScope scope = _scopes.CreateAsyncScope())
        {
            List<object> all = [];
            foreach (ISagaResumption resumption in scope.ServiceProvider.GetServices<ISagaResumption>())
                all.AddRange(await resumption.PendingAsync(stoppingToken));
            pending = all;
        }

        foreach (object message in pending)
        {
            try
            {
                await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IMessageBus>().SendAsync(message);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                LogNotResumed(error, message.GetType().Name);
            }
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not resume a saga with {Message} at startup; it is tried again on the next start")]
    private partial void LogNotResumed(Exception error, string message);
}

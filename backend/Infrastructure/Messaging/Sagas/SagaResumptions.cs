using Wolverine;

namespace TemplateApp.Infrastructure.Messaging.Sagas;

internal sealed partial class SagaResumptions : BackgroundService
{
    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LastRetry = TimeSpan.FromSeconds(60);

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

        TimeSpan wait = FirstRetry;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ResumeAsync(stoppingToken);
                return;
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                LogNotResumed(error, wait);
            }

            try
            {
                await Task.Delay(wait, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            wait = TimeSpan.FromTicks(Math.Min(wait.Ticks * 2, LastRetry.Ticks));
        }
    }

    private async Task ResumeAsync(CancellationToken stoppingToken)
    {
        await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
        IMessageBus bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        foreach (ISagaResumption resumption in scope.ServiceProvider.GetServices<ISagaResumption>())
        {
            foreach (object message in await resumption.PendingAsync(stoppingToken))
                await bus.SendAsync(message);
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not resume the sagas saved by an earlier version; trying again in {Wait}")]
    private partial void LogNotResumed(Exception error, TimeSpan wait);
}

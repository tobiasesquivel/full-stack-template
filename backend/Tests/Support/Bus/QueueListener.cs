using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Tests.Support.Hosts;
using Wolverine.Runtime;
using Wolverine.Transports;

namespace TemplateApp.Tests.Support.Bus;

internal static class QueueListener
{
    public const string TaskCounters = "projects.task-counters";
    public const string Closures = "users.account-closures";
    public const string Decisions = "auth.account-closures";

    private static readonly TimeSpan UntilStarted = TimeSpan.FromHours(1);

    public static ValueTask StopAsync(IsolatedApi api, string queue = TaskCounters) => Circuit(api, queue).PauseAsync(UntilStarted);

    public static ValueTask StartAsync(IsolatedApi api, string queue = TaskCounters) => Circuit(api, queue).StartAsync();

    private static IListenerCircuit Circuit(IsolatedApi api, string queue) =>
        api.Services.GetRequiredService<IWolverineRuntime>().Endpoints.AgentForLocalQueue(new Uri($"local://{queue}")) as IListenerCircuit
        ?? throw new InvalidOperationException($"{queue} is not a durable local queue.");
}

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

    public static async Task StartAsync(IsolatedApi api, string queue = TaskCounters)
    {
        IWolverineRuntime runtime = Runtime(api);
        await runtime.Storage.Inbox.ReleaseIncomingAsync(runtime.DurabilitySettings.AssignedNodeNumber, Address(queue));
        await Circuit(api, queue).StartAsync();
    }

    private static IListenerCircuit Circuit(IsolatedApi api, string queue) =>
        Runtime(api).Endpoints.AgentForLocalQueue(Address(queue)) as IListenerCircuit
        ?? throw new InvalidOperationException($"{queue} is not a durable local queue.");

    private static IWolverineRuntime Runtime(IsolatedApi api) => api.Services.GetRequiredService<IWolverineRuntime>();

    private static Uri Address(string queue) => new($"local://{queue}");
}

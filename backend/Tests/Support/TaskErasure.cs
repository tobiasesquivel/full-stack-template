using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Features.Tasks.DeleteOwnedTasks;
using Xunit;

namespace TemplateApp.Tests.Support;

internal static class TaskErasure
{
    public static async Task EraseTasksOfAsync(this IServiceProvider services, string ownerId)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        await ActivatorUtilities.CreateInstance<DeleteOwnedTasks>(scope.ServiceProvider)
            .EraseOwnerDataAsync(ownerId, TestContext.Current.CancellationToken);
    }
}

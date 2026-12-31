using System.Transactions;
using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Features.Tasks.DeleteOwnedTasks;
using TemplateApp.Infrastructure.Persistence.Transactions;
using Xunit;

namespace TemplateApp.Tests.Support;

internal static class TaskErasure
{
    public static async Task EraseTasksOfAsync(this IServiceProvider services, string ownerId)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        using TransactionScope transaction = CrossContextTransaction.Begin();
        await ActivatorUtilities.CreateInstance<DeleteOwnedTasks>(scope.ServiceProvider)
            .EraseOwnerDataAsync(ownerId, TestContext.Current.CancellationToken);
        transaction.Complete();
    }
}

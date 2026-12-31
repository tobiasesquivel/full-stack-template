using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Features.Auth.Contracts;
using TemplateApp.Features.Tasks;
using TemplateApp.Features.Tasks.CreateTask;
using TemplateApp.Features.Tasks.Persistence;
using Xunit;

namespace TemplateApp.Tests.Support;

internal static class HandlerCalls
{
    public static string Caller(params string[] permissions) => CallerGrants.New(permissions);

    public static THandler Handler<THandler>(this IServiceScope scope)
        where THandler : class =>
        ActivatorUtilities.CreateInstance<THandler>(new WithCallerGrants(scope.ServiceProvider));

    public static async Task<TaskResponse> CreateTaskAsync(this IServiceScope scope, string ownerId, string title)
    {
        var created = await scope.Handler<CreateTaskCommand.Handler>()
            .Handle(new CreateTaskCommand(ownerId, title, null), TestContext.Current.CancellationToken);
        Assert.False(created.IsError, string.Join(", ", created.ErrorsOrEmptyList.Select(error => error.Code)));
        await scope.SaveTasksAsync();
        return created.Value;
    }

    public static Task SaveTasksAsync(this IServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<TasksDbContext>().SaveChangesAsync(TestContext.Current.CancellationToken);

    private sealed class WithCallerGrants : IServiceProvider
    {
        private readonly IServiceProvider _inner;

        public WithCallerGrants(IServiceProvider inner)
        {
            _inner = inner;
        }

        public object? GetService(Type serviceType) =>
            serviceType == typeof(IAuthModule) ? new CallerGrants() : _inner.GetService(serviceType);
    }
}

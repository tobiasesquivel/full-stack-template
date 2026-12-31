using Microsoft.AspNetCore.Http.Timeouts;

namespace TemplateApp.Infrastructure.Http;

public static class ApiRequestTimeouts
{
    public static readonly TimeSpan Default = TimeSpan.FromSeconds(15);

    public static IServiceCollection AddApiRequestTimeouts(this IServiceCollection services) =>
        services.AddRequestTimeouts(options => options.DefaultPolicy = new RequestTimeoutPolicy
        {
            Timeout = Default,
            TimeoutStatusCode = StatusCodes.Status504GatewayTimeout,
        });
}

using Microsoft.AspNetCore.TestHost;

namespace TemplateApp.Tests.Support.Hosts;

internal sealed class InMemoryRoute(TestServer server) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using HttpMessageInvoker invoker = new(server.CreateHandler());
        return await invoker.SendAsync(request, cancellationToken);
    }
}

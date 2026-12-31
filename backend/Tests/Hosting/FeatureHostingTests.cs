using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Infrastructure.Hosting;
using TemplateApp.Infrastructure.Http;
using Xunit;

namespace TemplateApp.Tests.Hosting;

public sealed class FeatureHostingTests
{
    [Fact]
    public async Task AFeatureInTheHostAssembly_RegistersItsServices_AndAnswersItsPublicAndInternalRoutes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using WebApplication app = await StartAsync(includeInternal: true, ct);
        using HttpClient client = app.GetTestClient();

        Assert.Equal(["Invoices"], app.Services.GetRequiredService<HostFeatures>().Names);
        Assert.Equal("pública registrada", await client.GetStringAsync(new Uri("/api/v1/invoices", UriKind.Relative), ct));
        Assert.Equal("interna registrada", await client.GetStringAsync(new Uri("/internal/v1/invoices", UriKind.Relative), ct));
    }

    [Fact]
    public async Task WithoutInternalRoutes_TheInternalOnesAnswer404_AndThePublicOnesStillAnswer()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using WebApplication app = await StartAsync(includeInternal: false, ct);
        using HttpClient client = app.GetTestClient();

        Assert.Equal("pública registrada", await client.GetStringAsync(new Uri("/api/v1/invoices", UriKind.Relative), ct));
        using HttpResponseMessage hidden = await client.GetAsync(new Uri("/internal/v1/invoices", UriKind.Relative), ct);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    private static async Task<WebApplication> StartAsync(bool includeInternal, CancellationToken ct)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddVersionedApi();
        builder.Services.AddFeatures(typeof(InvoicesFeature).Assembly);
        WebApplication app = builder.Build();
        app.MapFeatures(includeInternal);
        await app.StartAsync(ct);
        return app;
    }
}

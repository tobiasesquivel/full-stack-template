using Serilog;
using TemplateApp.Infrastructure;
using TemplateApp.Infrastructure.Hosting;
using TemplateApp.Infrastructure.Http;
using TemplateApp.Infrastructure.Http.RateLimiting;
using TemplateApp.Infrastructure.Messaging;
using TemplateApp.Infrastructure.Observability;

Log.Logger = ObservabilityExtensions.ConfigureBootstrapLogger(new LoggerConfiguration()).CreateLogger();

try
{
    WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

    builder.Services.AddBackendInfrastructure(migratesPlatformSchema: true);
    builder.Services.AddTemplateObservability(builder.Environment, "templateapp-api");
    builder.Services.AddMessaging(typeof(TemplateApp.Hosts.Monolith.MonolithHost).Assembly);
    builder.Services.AddFeatures(typeof(TemplateApp.Hosts.Monolith.MonolithHost).Assembly);
    builder.Services.AddVersionedApi();
    builder.Services.AddApiRequestTimeouts();
    builder.Services.AddApiRateLimiting();
    builder.Services.AddApiSecurityHeaders();

    WebApplication app = builder.Build();

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi().WithDocumentPerVersion();
    }

    app.UseApiSecurityHeaders();
    app.UseSerilogRequestLogging(options => options.Logger = app.Services.GetRequiredService<Serilog.ILogger>());
    app.UseExceptionHandler();
    app.UseStatusCodePages();
    app.UseRequestTimeouts();
    app.UseAuthentication();
    app.UseRateLimiter();
    app.UseAuthorization();
    app.UseSessionAntiforgery();

    app.MapFeatures(includeInternal: app.Environment.IsEnvironment("Testing"));

    return await app.RunWithMessagingCommandsAsync(args);
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "Application terminated unexpectedly during startup");
    return 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}
public partial class Program;

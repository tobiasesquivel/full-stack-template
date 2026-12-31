using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Hosts.Monolith;
using Wolverine;

namespace TemplateApp.Tests.Support.Hosts;

public sealed class ApiHost : IDisposable
{
    private readonly WebApplicationFactory<MonolithHost> _factory;
    private readonly bool _kestrel;

    public ApiHost(
        string connectionString,
        IReadOnlyDictionary<string, string> settings,
        Action<IServiceCollection> configureServices,
        bool kestrel = false)
    {
        _factory = CreateFactory(connectionString, settings, configureServices);
        _kestrel = kestrel;
    }

    public IServiceProvider Services => _factory.Services;

    public static WebApplicationFactory<MonolithHost> CreateFactory(
        string connectionString,
        IReadOnlyDictionary<string, string> settings,
        Action<IServiceCollection> configureServices) =>
        new MonolithFactory(connectionString, settings, configureServices);

    public HttpClient CreateClient() => _kestrel
        ? _factory.CreateDefaultClient()
        : new(new InMemoryRoute(_factory.Server)) { BaseAddress = new Uri("http://localhost") };

    public void Start()
    {
        if (_kestrel)
        {
            _factory.UseKestrel(0);
            _factory.StartServer();
        }

        _ = _factory.Services;
    }

    public void Dispose() => _factory.Dispose();

    private sealed class MonolithFactory(
        string connectionString,
        IReadOnlyDictionary<string, string> settings,
        Action<IServiceCollection> configureServices) : WebApplicationFactory<MonolithHost>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
            builder.UseSetting("Session:AbsoluteExpirationDays", "7");
            builder.UseSetting("Session:IdleTimeoutMinutes", "30");
            builder.UseSetting("Outbox:RelayEnabled", "false");
            foreach ((string key, string value) in settings)
                builder.UseSetting(key, value);
            builder.ConfigureTestServices(services =>
            {
                services.UseWolverineSoloMode();
                configureServices(services);
            });
        }
    }
}

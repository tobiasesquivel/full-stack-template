using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Hosts.Monolith;
using Xunit;

namespace TemplateApp.Tests.Support.Hosts;

public sealed class ApiFixture : IAsyncLifetime
{
    private readonly string _connectionString;
    private ApiHost? _api;
    private readonly List<ApiHost> _isolated = new();

    public ApiFixture(PostgresFixture postgres)
    {
        _connectionString = postgres.ConnectionString;
    }

    public HttpClient CreateClient() => _api!.CreateClient();

    public IServiceProvider Services => _api!.Services;

    public HttpClient CreateIsolatedClient(out IServiceProvider services) =>
        CreateIsolatedClient(new Dictionary<string, string>(), out services);

    public HttpClient CreateIsolatedClient(IReadOnlyDictionary<string, string> settings, out IServiceProvider services) =>
        CreateIsolatedClient(settings, _ => { }, out services);

    public HttpClient CreateIsolatedClient(Action<IServiceCollection> configureServices, out IServiceProvider services) =>
        CreateIsolatedClient(new Dictionary<string, string>(), configureServices, out services);

    public HttpClient CreateIsolatedClient(
        IReadOnlyDictionary<string, string> settings,
        Action<IServiceCollection> configureServices,
        out IServiceProvider services)
    {
        ApiHost isolated = CreateIsolatedApi(settings, configureServices);
        services = isolated.Services;
        return isolated.CreateClient();
    }

    public ApiHost CreateIsolatedApi(IReadOnlyDictionary<string, string> settings, Action<IServiceCollection> configureServices)
    {
        ApiHost isolated = new(_connectionString, settings, configureServices);
        _isolated.Add(isolated);
        isolated.Start();
        return isolated;
    }

    public ValueTask InitializeAsync()
    {
        _api = new ApiHost(_connectionString, new Dictionary<string, string>(), _ => { });
        _api.Start();
        return ValueTask.CompletedTask;
    }

    public static WebApplicationFactory<MonolithHost> CreateFactory(string connectionString) =>
        ApiHost.CreateFactory(connectionString, new Dictionary<string, string>(), _ => { });

    public ValueTask DisposeAsync()
    {
        _api?.Dispose();
        foreach (ApiHost isolated in _isolated)
            isolated.Dispose();

        return ValueTask.CompletedTask;
    }
}

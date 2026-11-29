using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
#if (LABORATORIO)
using TemplateApp.Features.Tasks.Access;
#endif
using TemplateApp.Hosts.Monolith;
#if (LABORATORIO)
using TemplateApp.Hosts.Tasks;
#endif
using TemplateApp.Infrastructure.Persistence.Initialization;
using Wolverine;

namespace TemplateApp.Tests.Support.Hosts;

public sealed class ApiPair : IDisposable
{
    public const string MonolithAuthority = "monolith";
#if (LABORATORIO)
    public const string TasksAuthority = "tasks";
#endif
    public const string BrokerSetting = "Messaging:RabbitMqUri";
#if (LABORATORIO)
    private const string TasksPrefix = "/api/v1/tasks";
    private const string PermissionsDeclarationPrefix = "/internal/v1/feature-permissions/";
    private static readonly TimeSpan PermissionsDeclarationTimeout = TimeSpan.FromSeconds(30);
#endif

    private readonly MonolithFactory _monolith;
#if (LABORATORIO)
    private readonly TasksFactory _tasks;
#endif
    private readonly bool _kestrel;
    private readonly TaskCompletionSource<Func<HttpMessageHandler>> _monolithStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private KestrelRoute? _kestrelRoute;

    public ApiPair(
        string connectionString,
        IReadOnlyDictionary<string, string> settings,
        Action<IServiceCollection> configureServices,
        Func<HttpRequestMessage, HttpMessageHandler, HttpMessageHandler?>? interceptRemote = null,
        bool kestrel = false
#if (LABORATORIO)
        ,
        Action<IServiceCollection>? configureTasks = null
#endif
        )
    {
        _kestrel = kestrel;
        _monolith = new MonolithFactory(connectionString, settings, services =>
        {
            configureServices(services);
            RouteRemoteCalls(services, interceptRemote);
            services.AddHostedService(provider => new StartedSignal(provider, _monolithStarted, address => _kestrelRoute = new KestrelRoute(address)));
        });
#if (LABORATORIO)
        _tasks = new TasksFactory(connectionString, settings, services =>
        {
            configureServices(services);
            configureTasks?.Invoke(services);
            RouteRemoteCalls(services, interceptRemote);
        });
#endif
    }

    public WebApplicationFactory<MonolithHost> Monolith => _monolith;

#if (LABORATORIO)
    public WebApplicationFactory<TasksHost> Tasks => _tasks;

#endif
    public HttpClient CreateClient() => _kestrel
        ? _monolith.CreateDefaultClient()
#if (LABORATORIO)
        : new(new InMemoryRoutes(request => request.RequestUri!.AbsolutePath.StartsWith(TasksPrefix, StringComparison.OrdinalIgnoreCase)
            ? _tasks.Server
            : _monolith.Server))
#else
        : new(new InMemoryRoutes(_ => _monolith.Server))
#endif
        {
            BaseAddress = new Uri("http://localhost"),
        };

    public HttpClient CreateMonolithClient() => new(new InMemoryRoutes(_ => _monolith.Server)) { BaseAddress = new Uri("http://localhost") };

#if (LABORATORIO)
    public HttpClient CreateTasksClient() => new(new InMemoryRoutes(_ => _tasks.Server)) { BaseAddress = new Uri("http://localhost") };

#endif
    public void Start()
    {
        if (_kestrel)
        {
            _monolith.UseKestrel(0);
            _monolith.StartServer();
        }

        _ = _monolith.Services;
#if (LABORATORIO)
        _ = _tasks.Services;
        if (_monolith.Services.GetServices<IHostedService>().OfType<DatabaseInitialization>().Any())
            TasksDeclared.WaitAsync(PermissionsDeclarationTimeout).GetAwaiter().GetResult();
#endif
    }

#if (LABORATORIO)
    public Task TasksDeclared => _tasks.Services.GetRequiredService<PermissionsDeclaration>().Declared;

    public static bool IsPermissionsDeclaration(HttpRequestMessage request) =>
        request.RequestUri!.AbsolutePath.StartsWith(PermissionsDeclarationPrefix, StringComparison.Ordinal);

#endif
    public void Dispose()
    {
        _monolith.Dispose();
#if (LABORATORIO)
        _tasks.Dispose();
#endif
        _kestrelRoute?.Release();
    }

    private void RouteRemoteCalls(IServiceCollection services, Func<HttpRequestMessage, HttpMessageHandler, HttpMessageHandler?>? interceptRemote) =>
        services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(() =>
            new InterceptedRoutes(interceptRemote, new PairRoutes(this))));

    private HttpMessageHandler StartedMonolith()
    {
        if (!_monolithStarted.Task.IsCompletedSuccessfully)
            throw new HttpRequestException("The monolith has not started yet.");

        return _monolithStarted.Task.GetAwaiter().GetResult()();
    }

    internal static void ConfigureCommon(IWebHostBuilder builder, string connectionString, IReadOnlyDictionary<string, string> settings, Action<IServiceCollection> configureServices)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
        builder.UseSetting("Session:AbsoluteExpirationDays", "7");
        builder.UseSetting("Session:IdleTimeoutMinutes", "30");
#if (LABORATORIO)
        builder.UseSetting("Services:Tasks:BaseAddress", $"http://{TasksAuthority}/");
#endif
        builder.UseSetting("Services:Monolith:BaseAddress", $"http://{MonolithAuthority}/");
        builder.UseSetting("Outbox:RelayEnabled", "false");
        builder.UseSetting(BrokerSetting, "amqp://localhost:5672/");
        foreach ((string key, string value) in settings)
            builder.UseSetting(key, value);
        builder.ConfigureTestServices(services =>
        {
            services.UseWolverineSoloMode();
            if (!settings.ContainsKey(BrokerSetting))
                services.DisableAllExternalWolverineTransports();
            configureServices(services);
        });
    }

    internal sealed class MonolithFactory(
        string connectionString,
        IReadOnlyDictionary<string, string> settings,
        Action<IServiceCollection> configureServices) : WebApplicationFactory<MonolithHost>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            ConfigureCommon(builder, connectionString, settings, configureServices);
    }

#if (LABORATORIO)
    private sealed class TasksFactory(
        string connectionString,
        IReadOnlyDictionary<string, string> settings,
        Action<IServiceCollection> configureServices) : WebApplicationFactory<TasksHost>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            ConfigureCommon(builder, connectionString, settings, configureServices);
    }

#endif
    private sealed class StartedSignal(IServiceProvider services, TaskCompletionSource<Func<HttpMessageHandler>> started, Func<Uri, KestrelRoute> own) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            IServer server = services.GetRequiredService<IServer>();
            services.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted.Register(() => started.TrySetResult(Route(server)));
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        private Func<HttpMessageHandler> Route(IServer server)
        {
            if (server is TestServer memory)
                return memory.CreateHandler;

            Uri address = new(server.Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.First());
            KestrelRoute kestrel = own(address);
            return () => kestrel;
        }
    }

    private sealed class KestrelRoute(Uri address) : DelegatingHandler(new SocketsHttpHandler())
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri original = request.RequestUri!;
            request.RequestUri = new UriBuilder(original) { Scheme = address.Scheme, Host = address.Host, Port = address.Port }.Uri;
            try
            {
                return await base.SendAsync(request, cancellationToken);
            }
            finally
            {
                request.RequestUri = original;
            }
        }

        public void Release() => base.Dispose(true);

        protected override void Dispose(bool disposing)
        {
        }
    }

    private sealed class PairRoutes(ApiPair pair) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpMessageHandler target = request.RequestUri!.Host switch
            {
#if (LABORATORIO)
                TasksAuthority => pair._tasks.Server.CreateHandler(),
#endif
                MonolithAuthority => pair.StartedMonolith(),
                string other => throw new InvalidOperationException($"No in-memory host answers {other}."),
            };
            using HttpMessageInvoker invoker = new(target);
            return await invoker.SendAsync(request, cancellationToken);
        }
    }

    private sealed class InterceptedRoutes(Func<HttpRequestMessage, HttpMessageHandler, HttpMessageHandler?>? intercept, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpMessageHandler? replacement = intercept?.Invoke(request, InnerHandler!);
            if (replacement is null)
                return await base.SendAsync(request, cancellationToken);

            using HttpMessageInvoker invoker = new(replacement, disposeHandler: false);
            return await invoker.SendAsync(request, cancellationToken);
        }
    }
}

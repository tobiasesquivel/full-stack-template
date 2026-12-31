using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Polly.CircuitBreaker;
using Polly.RateLimiting;
using Polly.Timeout;
using TemplateApp.Infrastructure.Http.Remote;
using TemplateApp.Tests.Support.Faults;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;
using Xunit;

namespace TemplateApp.Tests.Remote;

public sealed class RemoteResilienceTests : IDisposable
{
    private const string Service = "Billing";
    private const string Payments = "/internal/v1/payments";
    private const string Recovered = "recovered";

    private readonly WireMockServer _billing = LoopbackWireMock.Start();

    [Fact]
    public async Task TransientFailure_TheGetIsRetried_AndTheCallerSeesTheAnswer()
    {
        _billing.Given(Invoices().UsingGet()).InScenario("flaky").WillSetStateTo(Recovered)
            .RespondWith(Response.Create().WithStatusCode(HttpStatusCode.ServiceUnavailable));
        _billing.Given(Invoices().UsingGet()).InScenario("flaky").WhenStateIs(Recovered)
            .RespondWith(Response.Create().WithStatusCode(HttpStatusCode.OK).WithBodyAsJson(new { isPaid = true }));
        await using ServiceProvider services = Services(RemoteRetry.Idempotent);

        Invoice? invoice = await services.GetRequiredService<BillingClient>()
            .FindAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new Invoice(IsPaid: true), invoice);
        Assert.Equal(2, _billing.LogEntries.Count());
    }

    [Fact]
    public async Task TransientFailure_ThePostIsRetried_WithTheSameBody()
    {
        _billing.Given(Request.Create().WithPath(Payments).UsingPost()).InScenario("flaky").WillSetStateTo(Recovered)
            .RespondWith(Response.Create().WithStatusCode(HttpStatusCode.ServiceUnavailable));
        _billing.Given(Request.Create().WithPath(Payments).UsingPost()).InScenario("flaky").WhenStateIs(Recovered)
            .RespondWith(Response.Create().WithStatusCode(HttpStatusCode.OK).WithBodyAsJson(new { isPaid = true }));
        await using ServiceProvider services = Services(RemoteRetry.Idempotent);
        Guid payment = Guid.NewGuid();

        Invoice? invoice = await services.GetRequiredService<BillingClient>()
            .PayAsync(payment, TestContext.Current.CancellationToken);

        Assert.Equal(new Invoice(IsPaid: true), invoice);
        string[] bodies = [.. _billing.LogEntries.Select(entry => entry.RequestMessage.Body ?? string.Empty)];
        Assert.Equal(2, bodies.Length);
        Assert.Equal(bodies[0], bodies[1]);
        Assert.Contains(payment.ToString(), bodies[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClientDeclaredNeverRetry_ATransientFailureReachesTheCaller_AfterOneCall()
    {
        _billing.Given(Request.Create().WithPath(Payments).UsingPost())
            .RespondWith(Response.Create().WithStatusCode(HttpStatusCode.ServiceUnavailable));
        await using ServiceProvider services = Services(RemoteRetry.Never);

        RemoteServiceUnavailableException unavailable = await Assert.ThrowsAsync<RemoteServiceUnavailableException>(
            () => services.GetRequiredService<BillingClient>().PayAsync(Guid.NewGuid(), TestContext.Current.CancellationToken));

        Assert.Null(unavailable.InnerException);
        Assert.Single(_billing.LogEntries);
    }

    [Fact]
    public async Task PersistentFailure_OpensTheCircuit_ThenCallsFailWithoutReachingTheServer_UntilAProbeSucceeds()
    {
        _billing.Given(Invoices().UsingGet())
            .RespondWith(Response.Create().WithStatusCode(HttpStatusCode.ServiceUnavailable));
        await using ServiceProvider services = Services(
            RemoteRetry.Idempotent,
            ("BreakerMinimumThroughput", "2"),
            ("BreakDuration", "00:00:02"));
        BillingClient billing = services.GetRequiredService<BillingClient>();
        CancellationToken ct = TestContext.Current.CancellationToken;

        RemoteServiceUnavailableException opening = await Assert.ThrowsAsync<RemoteServiceUnavailableException>(
            () => billing.FindAsync(ct));
        int callsWhenOpened = _billing.LogEntries.Count();
        RemoteServiceUnavailableException open = await Assert.ThrowsAsync<RemoteServiceUnavailableException>(
            () => billing.FindAsync(ct));
        int callsWhileOpen = _billing.LogEntries.Count();

        _billing.Reset();
        _billing.Given(Invoices().UsingGet())
            .RespondWith(Response.Create().WithStatusCode(HttpStatusCode.OK).WithBodyAsJson(new { isPaid = false }));
        await Task.Delay(TimeSpan.FromMilliseconds(2300), ct);
        Invoice? probe = await billing.FindAsync(ct);
        Invoice? closed = await billing.FindAsync(ct);

        Assert.Equal(2, callsWhenOpened);
        Assert.IsType<BrokenCircuitException>(opening.InnerException);
        Assert.Equal(callsWhenOpened, callsWhileOpen);
        Assert.IsType<BrokenCircuitException>(open.InnerException);
        Assert.Equal(new Invoice(IsPaid: false), probe);
        Assert.Equal(new Invoice(IsPaid: false), closed);
        Assert.Equal(2, _billing.LogEntries.Count());
    }

    [Fact]
    public async Task Bulkhead_ACallOverTheConcurrencyLimit_IsRejectedWithoutReachingTheServer()
    {
        HeldServer server = new();
        await using ServiceProvider services = Services(RemoteRetry.Idempotent, server, ("MaxConcurrentRequests", "1"));
        BillingClient billing = services.GetRequiredService<BillingClient>();
        CancellationToken ct = TestContext.Current.CancellationToken;

        Task<Invoice?> first = billing.FindAsync(ct);
        await server.Arrived.Task.WaitAsync(ct);
        RemoteServiceUnavailableException second = await Assert.ThrowsAsync<RemoteServiceUnavailableException>(
            () => billing.FindAsync(ct));
        server.Release.SetResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { isPaid = false }) });

        Assert.IsType<RateLimiterRejectedException>(second.InnerException);
        Assert.Equal(new Invoice(IsPaid: false), await first);
        Assert.Equal(1, server.Calls);
    }

    [Fact]
    public async Task HeadersArriveButTheBodyStalls_TheAttemptTimeoutCoversTheBody_AndTheCallerGets503()
    {
        StalledBodyServer server = new();
        await using ServiceProvider services = Services(
            RemoteRetry.Idempotent,
            server,
            ("Timeout", "00:00:00.300"),
            ("TotalTimeout", "00:00:02"),
            ("Retries", "1"));
        using CancellationTokenSource guard = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        guard.CancelAfter(TimeSpan.FromSeconds(10));

        RemoteServiceUnavailableException stalled = await Assert.ThrowsAsync<RemoteServiceUnavailableException>(
            () => services.GetRequiredService<BillingClient>().FindAsync(guard.Token));

        Assert.IsType<TimeoutRejectedException>(stalled.InnerException);
        Assert.Equal(2, server.Calls);
    }

    [Fact]
    public async Task PersistentTooManyRequests_AfterTheRetries_TheCallerGets503()
    {
        _billing.Given(Invoices().UsingGet())
            .RespondWith(Response.Create().WithStatusCode(HttpStatusCode.TooManyRequests).WithHeader("Retry-After", "86400"));
        await using ServiceProvider services = Services(RemoteRetry.Idempotent, ("Retries", "1"));

        RemoteServiceUnavailableException unavailable = await Assert.ThrowsAsync<RemoteServiceUnavailableException>(
            () => services.GetRequiredService<BillingClient>().FindAsync(TestContext.Current.CancellationToken));

        Assert.Null(unavailable.InnerException);
        Assert.Equal(2, _billing.LogEntries.Count());
    }

    public void Dispose() => _billing.Dispose();

    private static IRequestBuilder Invoices() =>
        Request.Create().WithPath("/internal/v1/invoices/1");

    private ServiceProvider Services(RemoteRetry retry, params (string Key, string Value)[] settings) =>
        Services(retry, primary: null, settings);

    private ServiceProvider Services(RemoteRetry retry, HttpMessageHandler? primary, params (string Key, string Value)[] settings)
    {
        string section = $"{RemoteServiceOptions.Section}:{Service}";
        Dictionary<string, string?> values = new()
        {
            [$"{section}:BaseAddress"] = $"{_billing.Url}/",
            [$"{section}:RetryDelay"] = "00:00:00.010",
            [$"{section}:Timeout"] = "00:00:10",
            [$"{section}:TotalTimeout"] = "00:00:30",
        };
        foreach ((string key, string value) in settings)
            values[$"{section}:{key}"] = value;

        ServiceCollection services = new();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
        services.AddLogging();
        services.AddMetrics();
        services.AddHttpContextAccessor();
        IHttpClientBuilder client = services.AddRemoteClient<BillingClient>(Service, retry);
        if (primary is not null)
            client.ConfigurePrimaryHttpMessageHandler(() => primary);
        return services.BuildServiceProvider();
    }

    private sealed record Invoice(bool IsPaid);

    private sealed class BillingClient(HttpClient http)
    {
        public Task<Invoice?> FindAsync(CancellationToken ct) =>
            ReadAsync(new HttpRequestMessage(HttpMethod.Get, "internal/v1/invoices/1"), ct);

        public Task<Invoice?> PayAsync(Guid paymentId, CancellationToken ct) =>
            ReadAsync(new HttpRequestMessage(HttpMethod.Post, "internal/v1/payments") { Content = JsonContent.Create(new { paymentId }) }, ct);

        private async Task<Invoice?> ReadAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using HttpRequestMessage sent = request;
            using HttpResponseMessage response = await http.SendRemoteAsync(sent, ct, HttpStatusCode.OK);
            return await response.Content.ReadFromJsonAsync<Invoice>(ct);
        }
    }

    private sealed class HeldServer : HttpMessageHandler
    {
        private int _calls;

        public TaskCompletionSource Arrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<HttpResponseMessage> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Calls => _calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            Arrived.TrySetResult();
            return Release.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class StalledBodyServer : HttpMessageHandler
    {
        private int _calls;

        public int Calls => _calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            System.IO.Pipelines.Pipe body = new();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(body.Reader.AsStream()),
            });
        }
    }
}

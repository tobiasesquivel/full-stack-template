using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Features.Users.OrchestrateAccountClosure;
using TemplateApp.Infrastructure.Messaging.Sagas;
using TemplateApp.Tests.Support;
using TemplateApp.Tests.Support.Hosts;
using Xunit;

namespace TemplateApp.Tests.Messaging;

public sealed class SagaResumptionsTests : IDisposable
{
    private readonly string _server;
    private readonly RabbitMqFixture _rabbit;
    private IsolatedApi? _api;

    public SagaResumptionsTests(PostgresFixture postgres, RabbitMqFixture rabbit)
    {
        _server = postgres.ConnectionString;
        _rabbit = rabbit;
    }

    [Fact]
    public async Task AResumptionThatFailsAtStartup_IsTriedAgain_UntilItSucceeds()
    {
        FlakyResumption flaky = new(failures: 2);
        _api = await IsolatedApi.StartAsync(_server, _rabbit.Uri, services =>
        {
            if (services.Any(service => service.ServiceType == typeof(IAccountClosureSteps)))
                services.AddSingleton<ISagaResumption>(flaky);
        });

        Assert.Equal(3, await Eventually.Async(() => Task.FromResult(flaky.Calls), calls => calls >= 3, TimeSpan.FromSeconds(30)));
    }

    public void Dispose() => _api?.Dispose();

    private sealed class FlakyResumption(int failures) : ISagaResumption
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<IReadOnlyList<object>> PendingAsync(CancellationToken ct) =>
            Interlocked.Increment(ref _calls) <= failures
                ? throw new InvalidOperationException("The database is not reachable yet.")
                : Task.FromResult<IReadOnlyList<object>>([]);
    }
}

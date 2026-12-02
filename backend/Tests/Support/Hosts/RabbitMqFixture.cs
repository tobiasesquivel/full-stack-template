using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Testcontainers.RabbitMq;
using TemplateApp.Tests.Support.Hosts;
using Xunit;

[assembly: AssemblyFixture(typeof(RabbitMqFixture))]

namespace TemplateApp.Tests.Support.Hosts;

public sealed class RabbitMqFixture : IAsyncLifetime
{
    public const string Image = "rabbitmq:4.4.1-management";
    public const int ManagementPort = 15672;
    private const string User = "templateapp";
    private const string Password = "templateapp";
    private static readonly TimeSpan AbandonedAfter = TimeSpan.FromHours(1);

    private RabbitMqContainer? _rabbit;

    public Uri Uri { get; private set; } = null!;

    public Uri ManagementUri { get; private set; } = null!;

    public static RabbitMqContainer Build() => Builder().Build();

    private static RabbitMqBuilder Builder() =>
        new RabbitMqBuilder(Image)
            .WithUsername(User)
            .WithPassword(Password)
            .WithPortBinding(ManagementPort, true);

    public async ValueTask InitializeAsync()
    {
        _rabbit = Builder()
            .WithReuse(ReusedContainers.Enabled)
            .WithLabel(ReusedContainers.Label, "rabbitmq")
            .Build();
        await _rabbit.StartAsync();
        Uri = new Uri(_rabbit.GetConnectionString());
        ManagementUri = new Uri($"http://{_rabbit.Hostname}:{_rabbit.GetMappedPublicPort(ManagementPort)}/");
        if (ReusedContainers.Enabled)
            await DeleteAbandonedQueuesAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_rabbit is not null && !ReusedContainers.Enabled)
            await _rabbit.DisposeAsync();
    }

    private async Task DeleteAbandonedQueuesAsync()
    {
        using HttpClient management = new() { BaseAddress = ManagementUri };
        management.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{User}:{Password}")));

        List<ManagedQueue> queues;
        try
        {
            queues = await management.GetFromJsonAsync<List<ManagedQueue>>("api/queues?columns=name,vhost,consumers,idle_since") ?? [];
        }
        catch (HttpRequestException)
        {
            return;
        }

        DateTimeOffset cutoff = DateTimeOffset.UtcNow - AbandonedAfter;
        foreach (ManagedQueue queue in queues.Where(queue => queue.IsAbandoned(cutoff)))
        {
            string path = $"api/queues/{Uri.EscapeDataString(queue.Vhost)}/{Uri.EscapeDataString(queue.Name)}";
            using HttpResponseMessage _ = await management.DeleteAsync(path);
        }
    }
}

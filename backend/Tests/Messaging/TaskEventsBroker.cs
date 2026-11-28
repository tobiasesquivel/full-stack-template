using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using TemplateApp.Tests.Support.Hosts;

namespace TemplateApp.Tests.Messaging;

internal sealed class TaskEventsBroker : IAsyncDisposable
{
    public const string Queue = "projects.task-counters";
    public const string DeadLetterQueue = "projects.task-counters.dlq";
    public const string Probe = "tests.probe";
    private const string Exchange = "tasks.task-events";

    private readonly IConnection _connection;
    private readonly IChannel _channel;
    private readonly HttpClient _management;
    private readonly string _prefix;

    private TaskEventsBroker(IConnection connection, IChannel channel, HttpClient management, string prefix)
    {
        _connection = connection;
        _channel = channel;
        _management = management;
        _prefix = prefix;
    }

    public static async Task<TaskEventsBroker> ConnectAsync(RabbitMqFixture rabbit, string prefix)
    {
        ConnectionFactory factory = new() { Uri = rabbit.Uri, ClientProvidedName = $"tests/{prefix}" };
        IConnection connection = await factory.CreateConnectionAsync();
        IChannel channel = await connection.CreateChannelAsync();
        HttpClient management = new() { BaseAddress = rabbit.ManagementUri };
        management.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(Uri.UnescapeDataString(rabbit.Uri.UserInfo))));
        return new TaskEventsBroker(connection, channel, management, prefix);
    }

    public string Name(string identifier) => $"{_prefix}-{identifier}";

    public Task PublishAsync(string type, Guid messageId, object payload, string version = "1") =>
        PublishAsync(Exchange, type, messageId, payload, version);

    public Task PublishUserDeletedAsync(Guid messageId, string userId) =>
        PublishAsync("users.user-events", "users.user-deleted", messageId, new { userId, deletedAt = DateTimeOffset.UtcNow });

    public Task PublishClosureRejectedAsync(Guid messageId, Guid closureId, string userId) =>
        PublishAsync("auth.account-events", "auth.account-closure-rejected", messageId, new { closureId, userId, reason = "Auth.LastSuperAdmin", rejectedAt = DateTimeOffset.UtcNow });

    public Task PublishHoldCommandAsync(Guid messageId, Guid closureId, string userId, Guid? attempt = null, string[]? participants = null) =>
        PublishAsync("users.closure-participants", "users.hold-owner-data", messageId, new { closureId, userId, requestedAt = DateTimeOffset.UtcNow, attempt = attempt ?? Guid.NewGuid(), participants = participants ?? ["Tasks"] });

    public Task PublishReleaseCommandAsync(Guid messageId, Guid closureId, string userId, Guid? attempt = null, string[]? participants = null) =>
        PublishAsync("users.closure-participants", "users.release-owner-data", messageId, new { closureId, userId, attempt = attempt ?? Guid.NewGuid(), participants = participants ?? ["Tasks"] });

    public Task PublishHeldReplyAsync(Guid messageId, Guid closureId, string userId, string participant, Guid attempt) =>
        PublishAsync("users.closure-participants", "users.owner-data-held", messageId, new { closureId, userId, participant, attempt, heldAt = DateTimeOffset.UtcNow });

    public Task PublishReleasedReplyAsync(Guid messageId, Guid closureId, string userId, string participant, Guid attempt) =>
        PublishAsync("users.closure-participants", "users.owner-data-released", messageId, new { closureId, userId, participant, attempt, releasedAt = DateTimeOffset.UtcNow });

    public async Task PublishAsync(string exchange, string type, Guid messageId, object payload, string version = "1")
    {
        BasicProperties properties = new()
        {
            MessageId = messageId.ToString(),
            Type = type,
            ContentType = "application/json",
            Persistent = true,
            Headers = new Dictionary<string, object?>
            {
                ["templateapp-message-id"] = messageId.ToString("D"),
                ["templateapp-message-version"] = version,
                ["templateapp-occurred-at"] = DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            },
        };
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(payload, JsonSerializerOptions.Web);
        await _channel.BasicPublishAsync(Name(exchange), type, mandatory: true, properties, body);
    }

    public async Task BindProbeAsync()
    {
        await _channel.ExchangeDeclareAsync(Name(Exchange), ExchangeType.Direct, durable: true);
        await _channel.QueueDeclareAsync(Name(Probe), durable: true, exclusive: false, autoDelete: false);
        foreach (string type in new[] { "tasks.task-created", "tasks.task-completed", "tasks.task-reopened", "tasks.task-deleted" })
            await _channel.QueueBindAsync(Name(Probe), Name(Exchange), type);
    }

    public Task ListenAsParticipantAsync(string queue) =>
        ListenAsync(queue, "users.closure-participants", "users.hold-owner-data", "users.release-owner-data");

    public async Task ListenAsync(string queue, string exchange, params string[] routingKeys)
    {
        await _channel.ExchangeDeclareAsync(Name(exchange), ExchangeType.Direct, durable: true);
        await _channel.QueueDeclareAsync(Name(queue), durable: true, exclusive: false, autoDelete: false);
        foreach (string routingKey in routingKeys)
            await _channel.QueueBindAsync(Name(queue), Name(exchange), routingKey);
    }

    public async Task PurgeAsync(string queue) =>
        await _channel.QueuePurgeAsync(Name(queue));

    public async Task<BasicGetResult?> TakeAsync(string queue) =>
        await _channel.BasicGetAsync(Name(queue), autoAck: true);

    public async Task<uint> CountAsync(string queue) =>
        await _channel.MessageCountAsync(Name(queue));

    public async Task BindLegacyAsync(string exchange, string routingKey, string queue)
    {
        await _channel.ExchangeDeclareAsync(Name(exchange), ExchangeType.Direct, durable: true);
        await _channel.QueueBindAsync(Name(queue), Name(exchange), routingKey);
    }

    public async Task<string[]> BindingKeysAsync(string queue)
    {
        using JsonDocument bindings = JsonDocument.Parse(await _management.GetStringAsync($"api/queues/%2F/{Uri.EscapeDataString(Name(queue))}/bindings"));
        return bindings.RootElement.EnumerateArray()
            .Where(binding => binding.GetProperty("source").GetString()!.Length > 0)
            .Select(binding => $"{binding.GetProperty("source").GetString()}:{binding.GetProperty("routing_key").GetString()}")
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    public async Task<int> ConsumersAsync(string queue)
    {
        using JsonDocument body = JsonDocument.Parse(await _management.GetStringAsync($"api/queues/%2F/{Uri.EscapeDataString(Name(queue))}"));
        return body.RootElement.TryGetProperty("consumers", out JsonElement consumers) ? consumers.GetInt32() : 0;
    }

    public async Task<int> CloseConnectionsAsync(string applicationName)
    {
        int closedCount = 0;
        using JsonDocument connections = JsonDocument.Parse(await _management.GetStringAsync("api/connections"));
        foreach (JsonElement connection in connections.RootElement.EnumerateArray())
        {
            string name = connection.GetProperty("name").GetString()!;
            if (!connection.TryGetProperty("client_properties", out JsonElement client)
                || !client.TryGetProperty("connection_name", out JsonElement label)
                || label.GetString() != $"{applicationName}/{_prefix}")
                continue;

            using HttpResponseMessage closed = await _management.DeleteAsync($"api/connections/{Uri.EscapeDataString(name)}");
            closed.EnsureSuccessStatusCode();
            closedCount++;
        }

        return closedCount;
    }

    public async ValueTask DisposeAsync()
    {
        await _channel.DisposeAsync();
        await _connection.DisposeAsync();
        _management.Dispose();
    }
}

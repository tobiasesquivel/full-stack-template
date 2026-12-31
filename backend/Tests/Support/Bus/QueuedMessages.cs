using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Infrastructure.Messaging.Bus;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Rows;
using Wolverine;
using Xunit;

namespace TemplateApp.Tests.Support.Bus;

internal static class QueuedMessages
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);

    public static async Task PublishAsync<TMessage>(this IsolatedApi api, Guid messageId, TMessage message, string version = "1")
        where TMessage : class
    {
        using IServiceScope scope = api.Services.CreateScope();
        DeliveryOptions options = new DeliveryOptions()
            .WithHeader(MessageHeaders.MessageId, messageId.ToString("D"))
            .WithHeader(MessageHeaders.Version, version)
            .WithHeader(MessageHeaders.OccurredAt, DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().PublishAsync(message, options);
    }

    public static Task<long> QueuedAsync(this IsolatedApi api) =>
        api.Services.CountAsync($"""SELECT count(*) AS "Value" FROM wolverine.wolverine_incoming_envelopes WHERE status = 'Incoming'""");

    public static async Task UntilHandledAsync(this IsolatedApi api) =>
        Assert.Equal(0, await Eventually.Async(api.QueuedAsync, waiting => waiting == 0, Wait));

    public static Task<string?> DeadLettersAsync(this IsolatedApi api) =>
        api.Services.TextAsync($"""SELECT string_agg(message_type || ':' || exception_type, ',' ORDER BY id) AS "Value" FROM wolverine.wolverine_dead_letters""");
}

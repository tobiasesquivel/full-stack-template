using System.Globalization;
using System.Text.Json.Serialization;

namespace TemplateApp.Tests.Support.Hosts;

internal sealed record ManagedQueue(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("vhost")] string Vhost,
    [property: JsonPropertyName("consumers")] int Consumers,
    [property: JsonPropertyName("idle_since")] string? IdleSince)
{
    public bool IsAbandoned(DateTimeOffset cutoff) =>
        Consumers == 0
        && DateTimeOffset.TryParse(IdleSince, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset idle)
        && idle < cutoff;
}

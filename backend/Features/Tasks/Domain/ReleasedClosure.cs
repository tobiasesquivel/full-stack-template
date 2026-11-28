namespace TemplateApp.Features.Tasks.Domain;

internal sealed class ReleasedClosure
{
    public required Guid ClosureId { get; init; }
    public required string OwnerId { get; init; }
    public DateTimeOffset ReleasedAt { get; init; }
}

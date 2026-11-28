namespace TemplateApp.Features.Tasks.PublishTaskEvents;

internal sealed record OwnerTasksHeldIntegrationEvent(Guid ClosureId, string UserId, string Participant, Guid Attempt, DateTimeOffset HeldAt);

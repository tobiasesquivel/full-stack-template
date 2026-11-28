namespace TemplateApp.Features.Tasks.ReleaseOwnerTasks;

internal sealed record ReleaseOwnerTasksIntegrationCommand(Guid ClosureId, string UserId, Guid Attempt, string[]? Participants);

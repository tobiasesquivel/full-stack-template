namespace TemplateApp.Features.Users.OrchestrateAccountClosure;

public sealed record OwnerDataReleasedIntegrationEvent(Guid ClosureId, string UserId, string Participant, Guid Attempt, DateTimeOffset ReleasedAt);

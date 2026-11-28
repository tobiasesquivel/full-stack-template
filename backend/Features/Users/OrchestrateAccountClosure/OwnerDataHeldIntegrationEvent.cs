namespace TemplateApp.Features.Users.OrchestrateAccountClosure;

public sealed record OwnerDataHeldIntegrationEvent(Guid ClosureId, string UserId, string Participant, Guid Attempt, DateTimeOffset HeldAt);

namespace TemplateApp.Features.Users.OrchestrateAccountClosure;

internal sealed record HoldOwnerDataIntegrationCommand(Guid ClosureId, string UserId, DateTimeOffset RequestedAt, Guid Attempt, string[] Participants);

namespace TemplateApp.Features.Users.OrchestrateAccountClosure;

internal sealed record ReleaseOwnerDataIntegrationCommand(Guid ClosureId, string UserId);

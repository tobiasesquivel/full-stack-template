using Wolverine;

namespace TemplateApp.Features.Users.OrchestrateAccountClosure;

public sealed record AccountClosureResend(Guid ClosureId, Guid Attempt, TimeSpan After) : TimeoutMessage(After);

namespace TemplateApp.Features.Tasks.Contracts;

public sealed record TaskDeletedInfo(Guid TaskId, string OwnerId, Guid? ProjectId, bool WasCompleted);

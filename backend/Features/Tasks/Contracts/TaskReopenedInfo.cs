namespace TemplateApp.Features.Tasks.Contracts;

public sealed record TaskReopenedInfo(Guid TaskId, string OwnerId, Guid? ProjectId, DateTimeOffset ReopenedAt);

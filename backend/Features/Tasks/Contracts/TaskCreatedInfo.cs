namespace TemplateApp.Features.Tasks.Contracts;

public sealed record TaskCreatedInfo(Guid TaskId, string OwnerId, Guid? ProjectId, DateTimeOffset CreatedAt);

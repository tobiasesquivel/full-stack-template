namespace TemplateApp.Features.Tasks.Contracts;

public sealed record TaskCompletedInfo(Guid TaskId, string OwnerId, Guid? ProjectId, DateTimeOffset CompletedAt);

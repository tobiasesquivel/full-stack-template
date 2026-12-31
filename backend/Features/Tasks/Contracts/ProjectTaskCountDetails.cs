namespace TemplateApp.Features.Tasks.Contracts;

public sealed record ProjectTaskCountDetails(Guid ProjectId, int Total, int Completed);

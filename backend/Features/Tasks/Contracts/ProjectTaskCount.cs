namespace TemplateApp.Features.Tasks.Contracts;

public sealed record ProjectTaskCount(Guid ProjectId, int Total, int Completed);

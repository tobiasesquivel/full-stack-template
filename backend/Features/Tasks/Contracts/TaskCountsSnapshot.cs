namespace TemplateApp.Features.Tasks.Contracts;

public sealed record TaskCountsSnapshot(IReadOnlyList<ProjectTaskCount> Counts, IReadOnlyList<Guid> CountedMessageIds);

namespace TemplateApp.Features.Tasks.Contracts;

public sealed record TaskCountsDetails(IReadOnlyList<ProjectTaskCountDetails> Counts, IReadOnlyList<Guid> CountedMessageIds);

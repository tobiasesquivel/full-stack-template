namespace TemplateApp.Features.Tasks.Contracts;

public interface ITasksModule
{
    Task<TaskCountsDetails> SnapshotTaskCountsAsync(CancellationToken ct);
}

namespace TemplateApp.Features.Tasks.Contracts;

public interface ITasksModule
{
    Task<TaskCountsSnapshot> SnapshotTaskCountsAsync(CancellationToken ct);
}

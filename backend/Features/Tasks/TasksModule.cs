using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using TemplateApp.Features.Tasks.Contracts;
using TemplateApp.Features.Tasks.Persistence;
using TemplateApp.Infrastructure.Messaging.Outbox;

namespace TemplateApp.Features.Tasks;

internal sealed class TasksModule : ITasksModule
{
    private readonly TasksDbContext _db;

    public TasksModule(TasksDbContext db)
    {
        _db = db;
    }

    public async Task<TaskCountsDetails> SnapshotTaskCountsAsync(CancellationToken ct)
    {
        await using IDbContextTransaction snapshot = await _db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        List<ProjectTaskCountDetails> counts = await _db.TaskItems
            .Where(t => t.ProjectId != null)
            .GroupBy(t => t.ProjectId!.Value)
            .Select(g => new ProjectTaskCountDetails(g.Key, g.Count(), g.Count(t => t.CompletedAt != null)))
            .ToListAsync(ct);
        List<Guid> counted = await _db.Set<OutboxMessage>()
            .Select(m => m.MessageId)
            .ToListAsync(ct);

        return new TaskCountsDetails(counts, counted);
    }
}

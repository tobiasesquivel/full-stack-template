using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using TemplateApp.Features.Tasks.Domain;
using TemplateApp.Features.Tasks.Persistence;
using TemplateApp.Infrastructure.Persistence.Ownership;

namespace TemplateApp.Features.Tasks.DeleteOwnedTasks;

internal sealed class DeleteOwnedTasks : IAccountClosureParticipant
{
    private readonly TasksDbContext _db;
    private readonly TimeProvider _clock;

    public DeleteOwnedTasks(TasksDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task EraseOwnerDataAsync(string userId, CancellationToken ct)
    {
        await using IDbContextTransaction transaction = await _db.Database.BeginTransactionAsync(ct);
        await OwnerTombstones.LockExclusiveAsync(_db, userId, ct);
        await OwnerTombstones.BuryAsync(_db, userId, _clock.GetUtcNow(), ct);

        List<TaskItem> owned = await _db.TaskItems.Where(t => t.OwnerId == userId).ToListAsync(ct);
        foreach (TaskItem item in owned)
            item.MarkDeleted();

        _db.TaskItems.RemoveRange(owned);
        await _db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using TemplateApp.Features.Tasks.Domain;
using TemplateApp.Features.Tasks.Persistence;
using TemplateApp.Features.Tasks.PublishTaskEvents;
using TemplateApp.Features.Tasks.Telemetry;
using TemplateApp.Infrastructure.Messaging;
using TemplateApp.Infrastructure.Messaging.Bus;
using TemplateApp.Infrastructure.Messaging.Inbox;

namespace TemplateApp.Features.Tasks.ReleaseOwnerTasks;

internal sealed partial class ReleaseOwnerTasks
{
    private readonly TasksDbContext _db;
    private readonly IntegrationEventPublisher _broker;
    private readonly TimeProvider _clock;
    private readonly ILogger<ReleaseOwnerTasks> _logger;

    public ReleaseOwnerTasks(TasksDbContext db, IntegrationEventPublisher broker, TimeProvider clock, ILogger<ReleaseOwnerTasks> logger)
    {
        _db = db;
        _broker = broker;
        _clock = clock;
        _logger = logger;
    }

    public async Task ExecuteAsync(Guid closureId, string ownerId, Guid attempt, IReadOnlyCollection<string> participants, EventContext context, CancellationToken ct)
    {
        AccountClosureTrace.Mark(closureId);
        if (!participants.Contains(TasksFeature.ClosureParticipant, StringComparer.Ordinal))
        {
            LogNotAsked(closureId, ownerId);
            return;
        }

        OwnerHold? hold;
        await using (IDbContextTransaction transaction = await _db.Database.BeginTransactionAsync(ct))
        {
            await OwnerTombstones.LockExclusiveAsync(_db, ownerId, ct);
            if (await OwnerTombstones.IsBuriedAsync(_db, ownerId, ct))
            {
                await transaction.CommitAsync(ct);
                LogOwnerDeleted(closureId, ownerId);
                return;
            }

            await OwnerTombstones.MarkReleasedAsync(_db, closureId, ownerId, _clock.GetUtcNow(), ct);
            hold = await _db.OwnerHolds.SingleOrDefaultAsync(h => h.OwnerId == ownerId && h.ClosureId == closureId, ct);
            if (await _db.TryAcceptAsync(context, ct) && hold is not null)
            {
                hold.Release(attempt, _clock.GetUtcNow());
                _db.OwnerHolds.Remove(hold);
                await _db.SaveChangesAsync(ct);
            }

            await transaction.CommitAsync(ct);
        }

        if (hold is not null)
        {
            LogReleased(closureId, ownerId);
            return;
        }

        DateTimeOffset now = _clock.GetUtcNow();
        await _broker.PublishAsync(
            new OwnerTasksReleasedIntegrationEvent(closureId, ownerId, TasksFeature.ClosureParticipant, attempt, now),
            new EventContext(Guid.NewGuid(), context.Consumer, now, now),
            ct);
        LogNothingHeld(closureId, ownerId);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Account closure {ClosureId} was rejected: Tasks releases the tasks of user {UserId}")]
    private partial void LogReleased(Guid closureId, string userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Account closure {ClosureId} was rejected: Tasks holds nothing of user {UserId} for it and answers released")]
    private partial void LogNothingHeld(Guid closureId, string userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Account closure {ClosureId}: the release command for user {UserId} does not name Tasks as a participant, Tasks ignores it")]
    private partial void LogNotAsked(Guid closureId, string userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Account closure {ClosureId}: user {UserId} was already deleted, Tasks ignores the release command")]
    private partial void LogOwnerDeleted(Guid closureId, string userId);
}

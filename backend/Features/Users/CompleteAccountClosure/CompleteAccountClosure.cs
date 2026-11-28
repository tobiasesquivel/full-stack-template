using Microsoft.EntityFrameworkCore;
using TemplateApp.Features.Users.Domain;
using TemplateApp.Features.Users.Persistence;
using TemplateApp.Features.Users.Telemetry;
using TemplateApp.Infrastructure.Persistence.Idempotency;
using TemplateApp.Infrastructure.Persistence.Ownership;

namespace TemplateApp.Features.Users.CompleteAccountClosure;

internal sealed partial class CompleteAccountClosure
{
    private readonly UsersDbContext _db;
    private readonly IEnumerable<IAccountClosureParticipant> _participants;
    private readonly IdempotencyKeys _keys;
    private readonly ILogger<CompleteAccountClosure> _logger;

    public CompleteAccountClosure(UsersDbContext db, IEnumerable<IAccountClosureParticipant> participants, IdempotencyKeys keys, ILogger<CompleteAccountClosure> logger)
    {
        _db = db;
        _participants = participants;
        _keys = keys;
        _logger = logger;
    }

    public async Task<bool> PurgeAsync(Guid closureId, string userId, DateTimeOffset now, CancellationToken ct)
    {
        if (_db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("The profile purge saves inside the transaction of the closure step that calls it.");

        AccountClosureTrace.Mark(closureId);
        foreach (IAccountClosureParticipant participant in _participants)
            await participant.EraseOwnerDataAsync(userId, ct);

        await _keys.ForgetOwnerAsync(userId, ct);
        UserProfile? profile = await _db.UserProfiles.SingleOrDefaultAsync(p => p.AuthId == userId, ct);
        if (profile is null)
            return false;

        profile.MarkDeleted(now);
        _db.UserProfiles.Remove(profile);
        LogCompleted(closureId, userId);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Account closure {ClosureId} completed: Users purged the data of its participants, the keys and the profile of user {UserId}")]
    private partial void LogCompleted(Guid closureId, string userId);
}

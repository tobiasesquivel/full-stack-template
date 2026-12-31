using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TemplateApp.Features.Users.Persistence;
using TemplateApp.Infrastructure.Messaging.Sagas;

namespace TemplateApp.Features.Users.OrchestrateAccountClosure;

internal sealed class AccountClosureResumption : ISagaResumption
{
    private readonly UsersDbContext _db;
    private readonly AccountClosureOptions _options;

    public AccountClosureResumption(UsersDbContext db, IOptions<AccountClosureOptions> options)
    {
        _db = db;
        _options = options.Value;
    }

    public async Task<IReadOnlyList<object>> PendingAsync(CancellationToken ct)
    {
        string[] remote = _options.RemoteParticipants;
        return await _db.AccountClosureSagas
            .AsNoTracking()
            .Where(s => s.State == AccountClosureState.Deciding
                || ((s.State == AccountClosureState.Holding || s.State == AccountClosureState.Releasing)
                    && (s.Participants == null || s.Participants.Any(participant => !remote.Contains(participant)))))
            .OrderBy(s => s.StartedAt)
            .Select(s => (object)new ResumeAccountClosure(s.Id))
            .ToListAsync(ct);
    }
}

using Microsoft.EntityFrameworkCore;
using TemplateApp.Features.Users.Persistence;
using TemplateApp.Infrastructure.Messaging.Sagas;

namespace TemplateApp.Features.Users.OrchestrateAccountClosure;

internal sealed class AccountClosureResumption : ISagaResumption
{
    private readonly UsersDbContext _db;

    public AccountClosureResumption(UsersDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<object>> PendingAsync(CancellationToken ct) =>
        await _db.AccountClosureSagas
            .AsNoTracking()
            .Where(s => s.Participants == null && (s.State == AccountClosureState.Holding || s.State == AccountClosureState.Releasing))
            .OrderBy(s => s.StartedAt)
            .Select(s => (object)new ResumeAccountClosure(s.Id))
            .ToListAsync(ct);
}

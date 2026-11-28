using Microsoft.EntityFrameworkCore;
using TemplateApp.Infrastructure.Persistence.Ownership;

namespace TemplateApp.Tests.Support.Contexts;

internal sealed class ProbeClosureParticipant : IAccountClosureParticipant
{
    private readonly ProbeDbContext _db;

    public ProbeClosureParticipant(ProbeDbContext db)
    {
        _db = db;
    }

    public Task EraseOwnerDataAsync(string userId, CancellationToken ct) =>
        _db.Items.Where(item => item.HolderId == userId).ExecuteDeleteAsync(ct);
}

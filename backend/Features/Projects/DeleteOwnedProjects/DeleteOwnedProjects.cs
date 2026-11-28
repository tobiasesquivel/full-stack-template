using Microsoft.EntityFrameworkCore;
using TemplateApp.Features.Projects.Persistence;
using TemplateApp.Infrastructure.Persistence.Ownership;

namespace TemplateApp.Features.Projects.DeleteOwnedProjects;

internal sealed class DeleteOwnedProjects : IAccountClosureParticipant
{
    private readonly ProjectsDbContext _db;

    public DeleteOwnedProjects(ProjectsDbContext db)
    {
        _db = db;
    }

    public async Task EraseOwnerDataAsync(string userId, CancellationToken ct)
    {
        _db.Projects.RemoveRange(await _db.Projects.Where(p => p.OwnerId == userId).ToListAsync(ct));
        await _db.SaveChangesAsync(ct);
    }
}

using System.Transactions;
using Microsoft.EntityFrameworkCore;
using TemplateApp.Features.Projects.Contracts;
using TemplateApp.Features.Projects.Domain;
using TemplateApp.Features.Projects.Persistence;

namespace TemplateApp.Features.Projects;

internal sealed class ProjectsModule : IProjectsModule
{
    private readonly ProjectsDbContext _db;

    public ProjectsModule(ProjectsDbContext db)
    {
        _db = db;
    }

    public async Task<ProjectAssignmentDetails?> LockAssignableAsync(string ownerId, Guid projectId, CancellationToken ct)
    {
        if (Transaction.Current is null)
            throw new InvalidOperationException("The project stays locked until the transaction that asked for it ends: ask inside an Atomic command.");

        Project? project = (await _db.Projects
            .FromSql($"""SELECT * FROM projects."Projects" WHERE "Id" = {projectId} AND "OwnerId" = {ownerId} FOR SHARE""")
            .AsNoTracking()
            .ToListAsync(ct)).SingleOrDefault();

        return project is null ? null : new ProjectAssignmentDetails(project.IsArchived);
    }
}

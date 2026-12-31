namespace TemplateApp.Features.Projects.Contracts;

public interface IProjectsModule
{
    Task<ProjectAssignment?> LockAssignableAsync(string ownerId, Guid projectId, CancellationToken ct);
}

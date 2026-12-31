namespace TemplateApp.Features.Projects.Contracts;

public interface IProjectsModule
{
    Task<ProjectAssignmentDetails?> LockAssignableAsync(string ownerId, Guid projectId, CancellationToken ct);
}

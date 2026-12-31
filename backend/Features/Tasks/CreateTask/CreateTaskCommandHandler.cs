using ErrorOr;
using TemplateApp.Features.Auth.Contracts;
using TemplateApp.Features.Projects.Contracts;
using TemplateApp.Features.Tasks.Access;
using TemplateApp.Features.Tasks.Domain;
using TemplateApp.Features.Tasks.Persistence;
using TemplateApp.Features.Tasks.Telemetry;

namespace TemplateApp.Features.Tasks.CreateTask;

internal sealed partial record CreateTaskCommand
{
    public sealed class Handler
    {
        private readonly TasksDbContext _db;
        private readonly IAuthModule _auth;
        private readonly IProjectsModule _projects;
        private readonly TimeProvider _clock;
        private readonly TaskMetrics _metrics;

        public Handler(TasksDbContext db, IAuthModule auth, IProjectsModule projects, TimeProvider clock, TaskMetrics metrics)
        {
            _db = db;
            _auth = auth;
            _projects = projects;
            _clock = clock;
            _metrics = metrics;
        }

        public async Task<ErrorOr<TaskResponse>> Handle(CreateTaskCommand command, CancellationToken ct)
        {
            if (!await _auth.HasPermissionAsync(command.CallerId, TasksPermissions.Create, ct))
                return TaskErrors.Forbidden;

            if (command.ProjectId is Guid projectId)
            {
                ProjectAssignment? project = await _projects.LockAssignableAsync(command.CallerId, projectId, ct);
                if (project is null)
                    return TaskErrors.ProjectNotAssignable;
                if (project.IsArchived)
                    return TaskErrors.ProjectArchived;
            }

            ErrorOr<LiveOwner> owner = await OwnerTombstones.FindLiveAsync(_db, command.CallerId, ct);
            if (owner.IsError)
                return owner.Errors;

            var item = TaskItem.Create(owner.Value, TaskItem.NormalizeTitle(command.Title), command.ProjectId, _clock.GetUtcNow());
            _db.TaskItems.Add(item);
            await _db.SaveChangesAsync(ct);
            _metrics.TaskCreated();

            return TaskResponses.From(item);
        }
    }
}

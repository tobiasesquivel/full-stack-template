using ErrorOr;
using Microsoft.EntityFrameworkCore;
using TemplateApp.Features.Auth.Contracts;
using TemplateApp.Features.Tasks.Access;
using TemplateApp.Features.Tasks.Persistence;

namespace TemplateApp.Features.Tasks.DeleteTask;

internal sealed partial record DeleteTaskCommand
{
    public sealed class Handler
    {
        private readonly TasksDbContext _db;
        private readonly IAuthModule _auth;

        public Handler(TasksDbContext db, IAuthModule auth)
        {
            _db = db;
            _auth = auth;
        }

        public async Task<ErrorOr<Success>> Handle(DeleteTaskCommand command, CancellationToken ct)
        {
            var item = await _db.TaskItems.SingleOrDefaultAsync(t => t.Id == command.Id, ct);
            if (item is null)
                return TaskErrors.NotFound(command.Id);

            if (!await _auth.CanAccessAsync(command.CallerId, item, TasksPermissions.Delete, ct))
                return TaskErrors.Forbidden;

            item.MarkDeleted();
            _db.TaskItems.Remove(item);
            await _db.SaveChangesAsync(ct);

            return Result.Success;
        }
    }
}

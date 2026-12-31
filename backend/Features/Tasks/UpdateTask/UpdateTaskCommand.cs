namespace TemplateApp.Features.Tasks.UpdateTask;

internal sealed partial record UpdateTaskCommand(string CallerId, Guid Id, string Title, bool IsCompleted, int? Version);

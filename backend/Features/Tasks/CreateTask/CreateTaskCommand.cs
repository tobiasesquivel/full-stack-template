namespace TemplateApp.Features.Tasks.CreateTask;

internal sealed partial record CreateTaskCommand(string CallerId, string Title, Guid? ProjectId);

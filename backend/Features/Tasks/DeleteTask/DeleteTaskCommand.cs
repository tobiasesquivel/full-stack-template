namespace TemplateApp.Features.Tasks.DeleteTask;

internal sealed partial record DeleteTaskCommand(string CallerId, Guid Id);

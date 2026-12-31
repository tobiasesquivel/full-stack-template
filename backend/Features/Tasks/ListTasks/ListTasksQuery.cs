namespace TemplateApp.Features.Tasks.ListTasks;

internal sealed partial record ListTasksQuery(string CallerId, string? Cursor, int PageSize);

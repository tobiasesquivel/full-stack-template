using FluentValidation;
using TemplateApp.Features.Tasks.Contracts;
using TemplateApp.Features.Tasks.Domain.Events;
using TemplateApp.Features.Tasks.MessageNames;
using TemplateApp.Features.Tasks.Persistence;
using TemplateApp.Features.Tasks.Telemetry;
using TemplateApp.Infrastructure.Hosting;
using TemplateApp.Infrastructure.Messaging;
using TemplateApp.Infrastructure.Messaging.Mediator;
using TemplateApp.Infrastructure.Messaging.Outbox;
using TemplateApp.Infrastructure.Persistence;
using TemplateApp.Infrastructure.Persistence.Ownership;

namespace TemplateApp.Features.Tasks;

internal sealed class TasksFeature : IFeature
{
    public void AddServices(IServiceCollection services)
    {
        services.AddMigratedDbContext<TasksDbContext>(TasksDbContext.Schema, adoptsLegacyTables: true);
        services.AddOutbox<TasksDbContext>();
        services.AddOutboxEvent<TaskCreated>(TaskEvents.Created, TaskEvents.Version);
        services.AddOutboxEvent<TaskCompleted>(TaskEvents.Completed, TaskEvents.Version);
        services.AddOutboxEvent<TaskReopened>(TaskEvents.Reopened, TaskEvents.Version);
        services.AddOutboxEvent<TaskDeleted>(TaskEvents.Deleted, TaskEvents.Version);
        services.AddIntegrationEventPublication<TaskCreatedInfo>(TaskEvents.Created, TaskEvents.Version);
        services.AddIntegrationEventPublication<TaskCompletedInfo>(TaskEvents.Completed, TaskEvents.Version);
        services.AddIntegrationEventPublication<TaskReopenedInfo>(TaskEvents.Reopened, TaskEvents.Version);
        services.AddIntegrationEventPublication<TaskDeletedInfo>(TaskEvents.Deleted, TaskEvents.Version);
        services.AddEventHandler<TaskCreated, PublishTaskEvents.TaskEventPublisher>();
        services.AddEventHandler<TaskCompleted, PublishTaskEvents.TaskEventPublisher>();
        services.AddEventHandler<TaskReopened, PublishTaskEvents.TaskEventPublisher>();
        services.AddEventHandler<TaskDeleted, PublishTaskEvents.TaskEventPublisher>();

        services.AddSingleton<TaskMetrics>();
        services.AddScoped<ITasksModule, TasksModule>();
        services.AddScoped<IAccountClosureParticipant, DeleteOwnedTasks.DeleteOwnedTasks>();
        services.AddMediatorHandler<CreateTask.CreateTaskCommand.Handler>(MediatorTransaction.Atomic);
        services.AddSingleton<IValidator<CreateTask.CreateTaskCommand>, CreateTask.CreateTaskCommandValidator>();
        services.AddMediatorHandler<ListTasks.ListTasksQuery.Handler>(MediatorTransaction.None);
        services.AddSingleton<IValidator<ListTasks.ListTasksQuery>, ListTasks.ListTasksQueryValidator>();
        services.AddMediatorHandler<GetTask.GetTaskQuery.Handler>(MediatorTransaction.None);
        services.AddMediatorHandler<UpdateTask.UpdateTaskCommand.Handler>(MediatorTransaction.Atomic);
        services.AddSingleton<IValidator<UpdateTask.UpdateTaskCommand>, UpdateTask.UpdateTaskCommandValidator>();
        services.AddMediatorHandler<DeleteTask.DeleteTaskCommand.Handler>(MediatorTransaction.Atomic);
    }

    public void MapEndpoints(RouteGroupBuilder api)
    {
        RouteGroupBuilder tasks = api.MapGroup("/tasks").RequireAuthorization();

        CreateTask.CreateTaskEndpoint.Map(tasks);
        ListTasks.ListTasksEndpoint.Map(tasks);
        GetTask.GetTaskEndpoint.Map(tasks);
        UpdateTask.UpdateTaskEndpoint.Map(tasks);
        DeleteTask.DeleteTaskEndpoint.Map(tasks);
    }
}

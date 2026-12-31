using FluentValidation;
using TemplateApp.Features.Projects.Contracts;
using TemplateApp.Features.Projects.MessageNames;
using TemplateApp.Features.Projects.Persistence;
using TemplateApp.Features.Tasks.Contracts;
using TemplateApp.Infrastructure.Persistence.Ownership;
using TemplateApp.Infrastructure.Hosting;
using TemplateApp.Infrastructure.Messaging;
using TemplateApp.Infrastructure.Messaging.Mediator;
using TemplateApp.Infrastructure.Persistence;

namespace TemplateApp.Features.Projects;

internal sealed class ProjectsFeature : IFeature
{
    public void AddServices(IServiceCollection services)
    {
        services.AddMigratedDbContext<ProjectsDbContext>(ProjectsDbContext.Schema, adoptsLegacyTables: false);
        services.AddScoped<IAccountClosureParticipant, DeleteOwnedProjects.DeleteOwnedProjects>();
        services.AddScoped<ProjectResponses>();
        services.AddScoped<IProjectsModule, ProjectsModule>();
        services.AddMediatorHandler<CreateProject.CreateProjectCommand.Handler>(MediatorTransaction.Atomic);
        services.AddSingleton<IValidator<CreateProject.CreateProjectCommand>, CreateProject.CreateProjectCommandValidator>();
        services.AddMediatorHandler<ListProjects.ListProjectsQuery.Handler>(MediatorTransaction.None);
        services.AddSingleton<IValidator<ListProjects.ListProjectsQuery>, ListProjects.ListProjectsQueryValidator>();
        services.AddMediatorHandler<GetProject.GetProjectQuery.Handler>(MediatorTransaction.None);
        services.AddMediatorHandler<UpdateProject.UpdateProjectCommand.Handler>(MediatorTransaction.Atomic);
        services.AddSingleton<IValidator<UpdateProject.UpdateProjectCommand>, UpdateProject.UpdateProjectCommandValidator>();
        services.AddScoped<ApplyTaskEvent.ApplyTaskEvent>();
        services.AddIntegrationEventHandler<TaskCreatedInfo, ApplyTaskEvent.TaskEventsConsumer>(TaskEvents.Created, TaskEvents.Version, TaskCountersProjection.Consumer);
        services.AddIntegrationEventHandler<TaskCompletedInfo, ApplyTaskEvent.TaskEventsConsumer>(TaskEvents.Completed, TaskEvents.Version, TaskCountersProjection.Consumer);
        services.AddIntegrationEventHandler<TaskReopenedInfo, ApplyTaskEvent.TaskEventsConsumer>(TaskEvents.Reopened, TaskEvents.Version, TaskCountersProjection.Consumer);
        services.AddIntegrationEventHandler<TaskDeletedInfo, ApplyTaskEvent.TaskEventsConsumer>(TaskEvents.Deleted, TaskEvents.Version, TaskCountersProjection.Consumer);
        services.AddScoped<RebuildTaskCounters.RebuildTaskCounters>();
        services.AddHostedService<RebuildTaskCounters.RebuildTaskCountersOnStartup>();
    }

    public void MapEndpoints(RouteGroupBuilder api)
    {
        RouteGroupBuilder projects = api.MapGroup("/projects").RequireAuthorization();

        CreateProject.CreateProjectEndpoint.Map(projects);
        ListProjects.ListProjectsEndpoint.Map(projects);
        GetProject.GetProjectEndpoint.Map(projects);
        UpdateProject.UpdateProjectEndpoint.Map(projects);
    }
}

using ErrorOr;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Features.Tasks;
using TemplateApp.Features.Tasks.CreateTask;
using TemplateApp.Features.Tasks.DeleteTask;
using TemplateApp.Features.Tasks.GetTask;
using TemplateApp.Features.Tasks.ListTasks;
using TemplateApp.Features.Tasks.UpdateTask;
using TemplateApp.Infrastructure.Messaging.Mediator;
using TemplateApp.Tests.Support.Hosts;
using Wolverine;
using Xunit;

namespace TemplateApp.Tests.Messaging;

public sealed class MediatorContractTests : IClassFixture<ApiFixture>
{
    private readonly ApiFixture _fixture;

    public MediatorContractTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public void EveryMediatorHandler_AnswersWithErrorOr()
    {
        IEnumerable<Type> handlers = _fixture.Services.GetServices<MediatorHandlerType>().Select(handler => handler.ClrType);

        Assert.All(handlers, handler =>
        {
            Type answer = handler.GetMethod("Handle")!.ReturnType;
            Assert.Equal(typeof(Task<>), answer.GetGenericTypeDefinition());
            Assert.Equal(typeof(ErrorOr<>), answer.GetGenericArguments()[0].GetGenericTypeDefinition());
        });
    }

    [Fact]
    public async Task ACommandThatFailsValidation_ThrowsInsteadOfAnsweringAnEmptySuccess()
    {
        using IServiceScope scope = _fixture.Services.CreateScope();
        IMessageBus bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        string owner = Guid.NewGuid().ToString();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var blank = await Assert.ThrowsAsync<ValidationException>(() =>
            bus.InvokeAsync<ErrorOr<TaskResponse>>(new CreateTaskCommand(owner, "   ", null), ct));
        var unversioned = await Assert.ThrowsAsync<ValidationException>(() =>
            bus.InvokeAsync<ErrorOr<TaskResponse>>(new UpdateTaskCommand(owner, Guid.NewGuid(), "Título", false, null), ct));
        var badPage = await Assert.ThrowsAsync<ValidationException>(() =>
            bus.InvokeAsync<ErrorOr<TaskListResponse>>(new ListTasksQuery(owner, "not-a-cursor", 0), ct));

        Assert.Equal(["Title"], blank.Errors.Select(error => error.PropertyName).Distinct());
        Assert.Equal(["Version"], unversioned.Errors.Select(error => error.PropertyName));
        Assert.Equal(["PageSize", "Cursor"], badPage.Errors.Select(error => error.PropertyName));
    }

    [Fact]
    public async Task ACommandThatFindsNothing_AnswersAnError()
    {
        using IServiceScope scope = _fixture.Services.CreateScope();
        IMessageBus bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        string admin = Guid.NewGuid().ToString();
        CancellationToken ct = TestContext.Current.CancellationToken;

        ErrorOr<TaskResponse> read = await bus.InvokeAsync<ErrorOr<TaskResponse>>(new GetTaskQuery(admin, Guid.NewGuid()), ct);
        ErrorOr<Success> deleted = await bus.InvokeAsync<ErrorOr<Success>>(new DeleteTaskCommand(admin, Guid.NewGuid()), ct);

        Assert.Equal("Task.NotFound", Assert.Single(read.Errors).Code);
        Assert.Equal("Task.NotFound", Assert.Single(deleted.Errors).Code);
    }
}

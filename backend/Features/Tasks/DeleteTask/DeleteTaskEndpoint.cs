using System.Security.Claims;
using ErrorOr;
using TemplateApp.Shared.Http;
using Wolverine;

namespace TemplateApp.Features.Tasks.DeleteTask;

internal static class DeleteTaskEndpoint
{
    public static void Map(IEndpointRouteBuilder tasks) => tasks.MapDelete("/{id:guid}", HandleAsync);

    private static async Task<IResult> HandleAsync(
        Guid id,
        IMessageBus bus,
        ClaimsPrincipal user,
        CancellationToken ct)
    {
        var command = new DeleteTaskCommand(user.GetCallerId(), id);
        ErrorOr<Success> result = await bus.InvokeAsync<ErrorOr<Success>>(command, ct);
        return ApiResults.ToResult(result, _ => Results.NoContent());
    }
}

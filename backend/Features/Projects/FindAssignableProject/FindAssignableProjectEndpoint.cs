using ErrorOr;
using TemplateApp.Shared.Architecture;
using TemplateApp.Shared.Http;
using Wolverine;

namespace TemplateApp.Features.Projects.FindAssignableProject;

[DuneExemption(DuneCheck.OwnedResourceAccess, "Ruta interna para Tasks: no hay usuario que llama, responde si el proyecto es del dueño que recibe en la ruta y da 404 si es de otro.")]
internal static class FindAssignableProjectEndpoint
{
    public static void Map(IEndpointRouteBuilder internalApi) =>
        internalApi.MapGet("/owners/{ownerId}/projects/{projectId:guid}", HandleAsync);

    private static async Task<IResult> HandleAsync(string ownerId, Guid projectId, IMessageBus bus, CancellationToken ct)
    {
        var command = new FindAssignableProjectQuery(ownerId, projectId);
        var result = await bus.InvokeAsync<ErrorOr<ProjectAssignmentResponse>>(command, ct);
        return ApiResults.ToResult(result, Results.Ok);
    }
}

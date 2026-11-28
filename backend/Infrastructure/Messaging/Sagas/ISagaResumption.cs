namespace TemplateApp.Infrastructure.Messaging.Sagas;

public interface ISagaResumption
{
    Task<IReadOnlyList<object>> PendingAsync(CancellationToken ct);
}

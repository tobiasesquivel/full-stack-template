namespace TemplateApp.Infrastructure.Persistence.Ownership;

public interface IAccountClosureParticipant
{
    Task EraseOwnerDataAsync(string userId, CancellationToken ct);
}

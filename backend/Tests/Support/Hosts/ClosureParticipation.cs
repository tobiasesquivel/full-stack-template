using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Infrastructure.Persistence;
using TemplateApp.Infrastructure.Persistence.Ownership;

namespace TemplateApp.Tests.Support.Hosts;

internal static class ClosureParticipation
{
    private const string Platform = "TemplateApp.Infrastructure.";
    private static readonly string[] Core = ["Auth", "Users"];

    public static IReadOnlyList<string> MissingParticipants(IServiceProvider services)
    {
        using IServiceScope scope = services.CreateScope();
        IServiceProvider provider = scope.ServiceProvider;
        HashSet<string> participants = provider.GetServices<IAccountClosureParticipant>()
            .Select(participant => OwnerOf(participant.GetType()))
            .ToHashSet(StringComparer.Ordinal);

        return provider.MigratedContexts()
            .Where(context => context.Model.TablesErasedWithOwner().Count > 0 && !context.GetType().Namespace!.StartsWith(Platform, StringComparison.Ordinal))
            .Select(context => OwnerOf(context.GetType()))
            .Distinct(StringComparer.Ordinal)
            .Where(feature => !Core.Contains(feature) && !participants.Contains(feature))
            .Order(StringComparer.Ordinal)
            .Select(feature => $"{feature} no implementa IAccountClosureParticipant")
            .ToList();
    }

    private static string OwnerOf(Type type)
    {
        string[] parts = type.Namespace!.Split('.');
        int features = Array.IndexOf(parts, "Features");
        return features >= 0 && features + 1 < parts.Length ? parts[features + 1] : type.Namespace!;
    }
}

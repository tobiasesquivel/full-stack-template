using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TemplateApp.Features.Users.OrchestrateAccountClosure;
using TemplateApp.Infrastructure.Messaging.Bus;
using TemplateApp.Infrastructure.Persistence;
using TemplateApp.Infrastructure.Persistence.Ownership;

namespace TemplateApp.Tests.Support.Hosts;

internal static class ClosureParticipation
{
    private const string HoldCommand = "users.hold-owner-data";
    private const string ReleaseCommand = "users.release-owner-data";
    private const string Platform = "TemplateApp.Infrastructure.";
    private static readonly string[] Core = ["Auth", "Users"];

    public static IReadOnlyList<string> MissingParticipants(ApiPair pair)
    {
        IReadOnlyList<string> remote = pair.Monolith.Services.GetRequiredService<IOptions<AccountClosureOptions>>().Value.RemoteParticipants;
        List<string> missing = [];
        using (IServiceScope scope = pair.Monolith.Services.CreateScope())
        {
            HashSet<string> local = scope.ServiceProvider.GetServices<IAccountClosureParticipant>().Select(p => OwnerOf(p.GetType())).ToHashSet(StringComparer.Ordinal);
            missing.AddRange(ErasingFeatures(scope.ServiceProvider).Where(feature => !Core.Contains(feature) && !local.Contains(feature)).Select(feature => $"Monolith: {feature}"));
        }

        using (IServiceScope scope = pair.Tasks.Services.CreateScope())
        {
            HashSet<string> listening = scope.ServiceProvider.GetServices<IntegrationEventSubscription>()
                .GroupBy(subscription => OwnerOf(subscription.Event.ClrType), StringComparer.Ordinal)
                .Where(owner => owner.Any(s => s.Event.Name == HoldCommand) && owner.Any(s => s.Event.Name == ReleaseCommand))
                .Select(owner => owner.Key)
                .ToHashSet(StringComparer.Ordinal);
            missing.AddRange(ErasingFeatures(scope.ServiceProvider).Where(feature => !listening.Contains(feature) || !remote.Contains(feature)).Select(feature => $"Tasks: {feature}"));
        }

        return missing;
    }

    private static IEnumerable<string> ErasingFeatures(IServiceProvider services) =>
        services.MigratedContexts()
            .Where(context => context.Model.TablesErasedWithOwner().Count > 0 && !context.GetType().Namespace!.StartsWith(Platform, StringComparison.Ordinal))
            .Select(context => OwnerOf(context.GetType()))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

    private static string OwnerOf(Type type)
    {
        string[] parts = type.Namespace!.Split('.');
        int features = Array.IndexOf(parts, "Features");
        return features >= 0 && features + 1 < parts.Length ? parts[features + 1] : type.Namespace!;
    }
}

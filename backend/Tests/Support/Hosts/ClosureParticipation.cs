using Microsoft.Extensions.DependencyInjection;
#if (LABORATORIO)
using Microsoft.Extensions.Options;
using TemplateApp.Features.Users.OrchestrateAccountClosure;
#endif
using TemplateApp.Infrastructure.Messaging.Bus;
using TemplateApp.Infrastructure.Persistence;
using TemplateApp.Infrastructure.Persistence.Ownership;

namespace TemplateApp.Tests.Support.Hosts;

internal static class ClosureParticipation
{
#if (LABORATORIO)
    public const string Exchange = "users.closure-participants";
    public const string HoldCommand = "users.hold-owner-data";
    public const string ReleaseCommand = "users.release-owner-data";
    public const string HeldReply = "users.owner-data-held";
    public const string ReleasedReply = "users.owner-data-released";
    public const string UserEvents = "users.user-events";
    public const string UserDeleted = "users.user-deleted";
#endif
    private const string Platform = "TemplateApp.Infrastructure.";
    private static readonly string[] Core = ["Auth", "Users"];

    public static IReadOnlyList<string> MissingParticipants(ApiPair pair)
    {
#if (LABORATORIO)
        IReadOnlyList<string> remote = pair.Monolith.Services.GetRequiredService<IOptions<AccountClosureOptions>>().Value.RemoteParticipants;
        return Missing(FactsOf(pair.Monolith.Services), FactsOf(pair.Tasks.Services), remote);
#else
        return [.. MissingInMonolith(FactsOf(pair.Monolith.Services))];
#endif
    }

#if (LABORATORIO)
    public static IReadOnlyList<string> Missing(HostFacts monolith, HostFacts other, IReadOnlyList<string> remote)
    {
        List<string> missing = [.. MissingInMonolith(monolith)];
        foreach (string feature in other.ErasingFeatures)
        {
            if (!remote.Contains(feature))
                missing.Add($"Tasks: {feature} no está en AccountClosure:RemoteParticipants");
            foreach (string command in new[] { HoldCommand, ReleaseCommand })
            {
                if (!other.Subscriptions.Contains(new BusName(feature, command, Exchange)))
                    missing.Add($"Tasks: {feature} no escucha {command} en {Exchange}");
            }

            foreach (string reply in new[] { HeldReply, ReleasedReply })
            {
                if (!other.Publications.Contains(new BusName(feature, reply, Exchange)))
                    missing.Add($"Tasks: {feature} no publica {reply} en {Exchange}");
            }

            if (!other.Subscriptions.Contains(new BusName(feature, UserDeleted, UserEvents)))
                missing.Add($"Tasks: {feature} no escucha {UserDeleted} en {UserEvents}");
        }

        return missing;
    }

#endif
    private static IEnumerable<string> MissingInMonolith(HostFacts monolith) =>
        monolith.ErasingFeatures
            .Where(feature => !Core.Contains(feature) && !monolith.LocalParticipants.Contains(feature))
            .Select(feature => $"Monolith: {feature} no implementa IAccountClosureParticipant");

    private static HostFacts FactsOf(IServiceProvider services)
    {
        using IServiceScope scope = services.CreateScope();
        IServiceProvider provider = scope.ServiceProvider;
        return new HostFacts(
            [.. provider.MigratedContexts()
                .Where(context => context.Model.TablesErasedWithOwner().Count > 0 && !context.GetType().Namespace!.StartsWith(Platform, StringComparison.Ordinal))
                .Select(context => OwnerOf(context.GetType()))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)],
            [.. provider.GetServices<IAccountClosureParticipant>().Select(participant => OwnerOf(participant.GetType()))],
            [.. provider.GetServices<IntegrationEventSubscription>().Select(s => new BusName(OwnerOf(s.Event.ClrType), s.Event.Name, s.Event.Exchange))],
            [.. provider.GetServices<IntegrationEventType>().Select(p => new BusName(OwnerOf(p.ClrType), p.Name, p.Exchange))]);
    }

    private static string OwnerOf(Type type)
    {
        string[] parts = type.Namespace!.Split('.');
        int features = Array.IndexOf(parts, "Features");
        return features >= 0 && features + 1 < parts.Length ? parts[features + 1] : type.Namespace!;
    }
}

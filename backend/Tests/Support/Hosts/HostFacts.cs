namespace TemplateApp.Tests.Support.Hosts;

internal sealed record HostFacts(IReadOnlyList<string> ErasingFeatures, IReadOnlyList<string> LocalParticipants, IReadOnlyList<BusName> Subscriptions, IReadOnlyList<BusName> Publications);

using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Features.Auth.Persistence;
using TemplateApp.Features.Users.OrchestrateAccountClosure;
using TemplateApp.Infrastructure.Messaging;
using TemplateApp.Infrastructure.Messaging.Bus;
using TemplateApp.Tests.Support.Hosts;

namespace TemplateApp.Tests.Support.Closures;

internal sealed class RemoteParticipantProbe : IIntegrationEventHandler<HoldOwnerDataIntegrationCommand>, IIntegrationEventHandler<ReleaseOwnerDataIntegrationCommand>
{
    public const string Name = "Probe";
    public const string Hold = "users.hold-owner-data";
    public const string Release = "users.release-owner-data";
    private const string Queue = "tests.closure-participant";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);

    private readonly ConcurrentQueue<ParticipantCommand> _received = new();

    public static Dictionary<string, string> Settings { get; } = new() { ["AccountClosure:RemoteParticipants:0"] = Name };

    public bool Listening { get; set; } = true;

    public void Install(IServiceCollection services)
    {
        services.AddSingleton<IIntegrationEventHandler<HoldOwnerDataIntegrationCommand>>(this);
        services.AddSingleton<IIntegrationEventHandler<ReleaseOwnerDataIntegrationCommand>>(this);
        services.AddIntegrationEventHandler<HoldOwnerDataIntegrationCommand, RemoteParticipantProbe>(Hold, 1, Queue);
        services.AddIntegrationEventHandler<ReleaseOwnerDataIntegrationCommand, RemoteParticipantProbe>(Release, 1, Queue);
    }

    public async Task<ParticipantCommand> NextAsync(IsolatedApi api)
    {
        ParticipantCommand? command = await Eventually.Async(
            async () =>
            {
                await api.PublishOutboxAsync<AuthDbContext>();
                return _received.TryDequeue(out ParticipantCommand? received) ? received : null;
            },
            received => received is not null,
            Wait);
        return command ?? throw new TimeoutException($"The probe participant received no command in {Wait}.");
    }

    public Task HandleAsync(HoldOwnerDataIntegrationCommand @event, EventContext context, CancellationToken ct) =>
        ReceiveAsync(new ParticipantCommand(Hold, @event.Attempt, string.Join(',', @event.Participants)));

    public Task HandleAsync(ReleaseOwnerDataIntegrationCommand @event, EventContext context, CancellationToken ct) =>
        ReceiveAsync(new ParticipantCommand(Release, @event.Attempt, string.Join(',', @event.Participants)));

    private Task ReceiveAsync(ParticipantCommand command)
    {
        if (Listening)
            _received.Enqueue(command);
        return Task.CompletedTask;
    }
}

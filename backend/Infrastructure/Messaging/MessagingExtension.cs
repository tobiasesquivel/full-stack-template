using System.Globalization;
using System.Text.Json;
using JasperFx.CodeGeneration;
using JasperFx.CodeGeneration.Model;
using FluentValidation;
using Wolverine;
using Wolverine.FluentValidation;
using TemplateApp.Infrastructure.Messaging.Bus;
using TemplateApp.Infrastructure.Messaging.Mediator;
using TemplateApp.Infrastructure.Messaging.Sagas;

namespace TemplateApp.Infrastructure.Messaging;

internal sealed class MessagingExtension : IWolverineExtension
{
    private static readonly TimeSpan AbandonedMessageAge = TimeSpan.FromMinutes(5);

    private readonly IReadOnlyList<IntegrationEventType> _published;
    private readonly IReadOnlyList<IntegrationEventSubscription> _subscriptions;
    private readonly IReadOnlyList<IntegrationCommandType> _commands;
    private readonly IReadOnlyList<SagaType> _sagas;
    private readonly IReadOnlyList<SagaSubscription> _sagaMessages;
    private readonly IReadOnlyList<MediatorHandlerType> _mediatorHandlers;

    public MessagingExtension(
        IEnumerable<IntegrationEventType> published,
        IEnumerable<IntegrationEventSubscription> subscriptions,
        IEnumerable<IntegrationCommandType> commands,
        IEnumerable<SagaType> sagas,
        IEnumerable<SagaSubscription> sagaMessages,
        IEnumerable<MediatorHandlerType> mediatorHandlers)
    {
        _published = published.ToList();
        _subscriptions = subscriptions.ToList();
        _commands = commands.ToList();
        _sagas = sagas.ToList();
        _sagaMessages = sagaMessages.ToList();
        _mediatorHandlers = mediatorHandlers.ToList();
    }

    public void Configure(WolverineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.CodeGeneration.TypeLoadMode = TypeLoadMode.Static;
        options.Discovery.DisableConventionalDiscovery();
        options.ServiceLocationPolicy = ServiceLocationPolicy.AlwaysAllowed;
        options.Durability.UseSyncRetryBlock = true;
        options.Durability.InboxStaleTime = AbandonedMessageAge;
        options.UseSystemTextJsonForSerialization(json => json.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
        QueueFailureRules.Apply(options.Policies);
        options.Policies.Add(new MessagingChainPolicy(_mediatorHandlers.Select(handler => handler.ClrType).ToHashSet()));

        MessageQueues queues = new(_subscriptions, _sagaMessages);
        foreach (IntegrationEventSubscription subscription in _subscriptions)
        {
            Listen(options, subscription.Event, subscription.Queue);
            options.AddMessageHandler(subscription.Event.ClrType, CreateHandler(subscription));
        }

        foreach (SagaType saga in _sagas)
            options.Discovery.IncludeType(saga.ClrType);

        foreach (SagaSubscription subscription in _sagaMessages)
        {
            IntegrationEnvelopeCheck.Expect(subscription.Message);
            Listen(options, subscription.Message, subscription.Queue);
        }

        HashSet<Type> checkedMessages = _sagaMessages.Select(subscription => subscription.Message.ClrType).ToHashSet();
        options.Policies.AddMiddleware(typeof(IntegrationEnvelopeCheck), chain => checkedMessages.Contains(chain.MessageType));

        foreach (IntegrationEventType type in _published)
        {
            IntegrationEventNaming.Register(type);
            if (queues.Of(type) is { } queue)
                options.PublishMessage(type.ClrType).ToLocalQueue(queue);
        }

        foreach (IntegrationCommandType command in _commands)
        {
            IntegrationEventNaming.Register(command.Command);
            if (queues.Of(command.Command) is { } queue)
                options.PublishMessage(command.Command.ClrType)
                    .To(new Uri($"local://{queue}"))
                    .CustomizeOutgoing(envelope => Stamp(envelope, command.Command));
        }

        foreach (MediatorHandlerType handler in _mediatorHandlers)
            IncludeMediatorHandler(options, handler.ClrType);
    }

    private static void Listen(WolverineOptions options, IntegrationEventType message, string queue)
    {
        IntegrationEventNaming.Register(message);
        options.RegisterMessageType(message.ClrType, message.Name);
        options.LocalQueue(queue).UseDurableInbox().Sequential();
    }

    private static void IncludeMediatorHandler(WolverineOptions options, Type handler)
    {
        options.Discovery.IncludeType(handler);
        Type message = handler.GetMethod("Handle")!.GetParameters()[0].ParameterType;
        IEnumerable<Type> hidden = handler.GetConstructors()
            .SelectMany(constructor => constructor.GetParameters())
            .Select(parameter => parameter.ParameterType)
            .Append(typeof(IValidator<>).MakeGenericType(message))
            .Append(typeof(IFailureAction<>).MakeGenericType(message))
            .Where(type => !type.IsVisible);
        foreach (Type dependency in hidden)
            options.CodeGeneration.AlwaysUseServiceLocationFor(dependency);
    }

    private static void Stamp(Envelope envelope, IntegrationEventType type)
    {
        envelope.Headers[MessageHeaders.MessageId] = envelope.Id.ToString("D");
        envelope.Headers[MessageHeaders.Version] = type.Version.ToString(CultureInfo.InvariantCulture);
        envelope.Headers[MessageHeaders.OccurredAt] = (envelope.SentAt == default ? DateTimeOffset.UtcNow : envelope.SentAt).ToString("O", CultureInfo.InvariantCulture);
    }

    private static Wolverine.Runtime.Handlers.MessageHandler CreateHandler(IntegrationEventSubscription subscription) =>
        (Wolverine.Runtime.Handlers.MessageHandler)Activator.CreateInstance(
            typeof(IntegrationEventHandler<>).MakeGenericType(subscription.Event.ClrType),
            subscription)!;
}

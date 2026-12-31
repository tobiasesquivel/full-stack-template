using TemplateApp.Features.Auth.Contracts;
using TemplateApp.Features.Users.MessageNames;
using TemplateApp.Features.Users.Telemetry;
using Wolverine;
using Wolverine.Persistence.Sagas;

namespace TemplateApp.Features.Users.OrchestrateAccountClosure;

public sealed partial class AccountClosureSaga : Saga
{
    private const string Resume = "resume";

    public Guid Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public AccountClosureState State { get; set; }
    public string? Reason { get; set; }
    public bool Overdue { get; set; }
    public List<string>? Participants { get; set; }
    public List<string> Awaiting { get; set; } = [];
    public Guid Attempt { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset StateChangedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public int Version { get; set; }

    internal static (AccountClosureSaga Saga, object[] Messages) Open(
        Guid closureId,
        string userId,
        DateTimeOffset now,
        AccountClosureOptions options)
    {
        AccountClosureSaga saga = new()
        {
            Id = closureId,
            UserId = userId,
            State = options.RemoteParticipants.Length > 0 ? AccountClosureState.Holding : AccountClosureState.Deciding,
            Participants = [.. options.RemoteParticipants],
            Awaiting = [.. options.RemoteParticipants],
            StartedAt = now,
            StateChangedAt = now,
        };
        AccountClosureOverdue overdue = new(closureId, options.OverdueAfter);
        if (saga.State == AccountClosureState.Deciding)
            return (saga, [new DecideAccountClosureInfo(closureId, userId), overdue]);

        saga.Attempt = Guid.NewGuid();
        return (saga, [saga.HoldCommand(now), new AccountClosureResend(closureId, saga.Attempt, options.ResendAfter), overdue]);
    }

    public DecideAccountClosureInfo? Handle(
        [SagaIdentityFrom(nameof(OwnerDataHeldIntegrationEvent.ClosureId))] OwnerDataHeldIntegrationEvent held,
        TimeProvider clock,
        ILogger<AccountClosureSaga> logger)
    {
        if (!TryCheckIn(held.Participant, held.Attempt, ClosureParticipants.OwnerDataHeld, AccountClosureState.Holding, logger) || Awaiting.Count > 0)
            return null;

        MoveTo(AccountClosureState.Deciding, ClosureParticipants.OwnerDataHeld, clock, logger);
        return new DecideAccountClosureInfo(Id, UserId);
    }

    public async Task Handle(
        [SagaIdentityFrom(nameof(AccountDeletedInfo.ClosureId))] AccountDeletedInfo deleted,
        IAccountClosureSteps steps,
        TimeProvider clock,
        ILogger<AccountClosureSaga> logger,
        CancellationToken ct)
    {
        if (!Accepts(AuthEvents.AccountDeleted, logger, AccountClosureState.Holding, AccountClosureState.Deciding))
            return;

        MoveTo(AccountClosureState.Completed, AuthEvents.AccountDeleted, clock, logger);
        Awaiting = [];
        FinishedAt = StateChangedAt;
        await steps.CompleteAsync(Id, UserId, StartedAt, StateChangedAt, ct);
    }

    public async Task<OutgoingMessages> Handle(
        [SagaIdentityFrom(nameof(AccountClosureRejectedInfo.ClosureId))] AccountClosureRejectedInfo rejected,
        IAccountClosureSteps steps,
        TimeProvider clock,
        ILogger<AccountClosureSaga> logger,
        CancellationToken ct)
    {
        if (!Accepts(AuthEvents.AccountClosureRejected, logger, AccountClosureState.Holding, AccountClosureState.Deciding))
            return [];

        Reason = rejected.Reason;
        Participants ??= [.. steps.RemoteParticipants];
        return await ReleaseAsync(AuthEvents.AccountClosureRejected, steps, clock, logger, ct);
    }

    public async Task Handle(
        [SagaIdentityFrom(nameof(OwnerDataReleasedIntegrationEvent.ClosureId))] OwnerDataReleasedIntegrationEvent released,
        IAccountClosureSteps steps,
        TimeProvider clock,
        ILogger<AccountClosureSaga> logger,
        CancellationToken ct)
    {
        if (!TryCheckIn(released.Participant, released.Attempt, ClosureParticipants.OwnerDataReleased, AccountClosureState.Releasing, logger) || Awaiting.Count > 0)
            return;

        await RejectAsync(ClosureParticipants.OwnerDataReleased, steps, clock, logger, ct);
    }

    public async Task<OutgoingMessages> Handle(
        [SagaIdentityFrom(nameof(ResumeAccountClosure.ClosureId))] ResumeAccountClosure resume,
        IAccountClosureSteps steps,
        TimeProvider clock,
        ILogger<AccountClosureSaga> logger,
        CancellationToken ct)
    {
        if (!Accepts(Resume, logger, AccountClosureState.Holding, AccountClosureState.Deciding, AccountClosureState.Releasing))
            return [];

        bool answerable = Participants?.All(participant => steps.RemoteParticipants.Contains(participant, StringComparer.Ordinal)) ?? false;
        if (!answerable)
            Participants = [.. steps.RemoteParticipants];
        else if (State != AccountClosureState.Deciding)
            return [];

        LogResumed(logger, Id, State, string.Join(", ", Participants!));
        if (State == AccountClosureState.Deciding)
            return [new DecideAccountClosureInfo(Id, UserId)];

        if (State == AccountClosureState.Releasing)
            return await ReleaseAsync(Resume, steps, clock, logger, ct);

        Awaiting = [.. Participants];
        if (Awaiting.Count == 0)
        {
            MoveTo(AccountClosureState.Deciding, Resume, clock, logger);
            return [new DecideAccountClosureInfo(Id, UserId)];
        }

        Attempt = Guid.NewGuid();
        return [HoldCommand(clock.GetUtcNow()), new AccountClosureResend(Id, Attempt, steps.ResendAfter)];
    }

    public OutgoingMessages Handle(
        [SagaIdentityFrom(nameof(AccountClosureResend.ClosureId))] AccountClosureResend resend,
        IAccountClosureSteps steps,
        TimeProvider clock,
        ILogger<AccountClosureSaga> logger)
    {
        AccountClosureTrace.Mark(Id);
        if (State is not (AccountClosureState.Holding or AccountClosureState.Releasing) || resend.Attempt != Attempt || Awaiting.Count == 0)
            return [];

        LogResent(logger, Id, State, string.Join(", ", Awaiting));
        object command = State == AccountClosureState.Holding
            ? HoldCommand(clock.GetUtcNow())
            : new ReleaseOwnerDataIntegrationCommand(Id, UserId, Attempt, [.. Awaiting]);
        return [command, new AccountClosureResend(Id, Attempt, steps.ResendAfter)];
    }

    public void Handle(
        [SagaIdentityFrom(nameof(AccountClosureOverdue.ClosureId))] AccountClosureOverdue overdue,
        IAccountClosureSteps steps,
        ILogger<AccountClosureSaga> logger)
    {
        if (State is AccountClosureState.Completed or AccountClosureState.Rejected || Overdue)
            return;

        Overdue = true;
        steps.MarkOverdue(State.ToString());
        LogOverdue(logger, Id, State, string.Join(", ", Awaiting), overdue.After);
    }

    public static void NotFound(OwnerDataHeldIntegrationEvent held, ILogger<AccountClosureSaga> logger) =>
        LogUnknown(logger, held.ClosureId, ClosureParticipants.OwnerDataHeld);

    public static void NotFound(OwnerDataReleasedIntegrationEvent released, ILogger<AccountClosureSaga> logger) =>
        LogUnknown(logger, released.ClosureId, ClosureParticipants.OwnerDataReleased);

    public static void NotFound(AccountDeletedInfo deleted, ILogger<AccountClosureSaga> logger) =>
        LogUnknown(logger, deleted.ClosureId, AuthEvents.AccountDeleted);

    public static void NotFound(AccountClosureRejectedInfo rejected, ILogger<AccountClosureSaga> logger) =>
        LogUnknown(logger, rejected.ClosureId, AuthEvents.AccountClosureRejected);

    public static void NotFound(ResumeAccountClosure resume, ILogger<AccountClosureSaga> logger) =>
        LogUnknown(logger, resume.ClosureId, Resume);

    public static void NotFound(AccountClosureResend resend)
    {
    }

    public static void NotFound(AccountClosureOverdue overdue)
    {
    }

    private HoldOwnerDataIntegrationCommand HoldCommand(DateTimeOffset now) => new(Id, UserId, now, Attempt, [.. Awaiting]);

    private async Task<OutgoingMessages> ReleaseAsync(string reply, IAccountClosureSteps steps, TimeProvider clock, ILogger logger, CancellationToken ct)
    {
        Awaiting = [.. Participants!];
        if (Awaiting.Count == 0)
        {
            await RejectAsync(reply, steps, clock, logger, ct);
            return [];
        }

        if (State != AccountClosureState.Releasing)
            MoveTo(AccountClosureState.Releasing, reply, clock, logger);

        Attempt = Guid.NewGuid();
        return [new ReleaseOwnerDataIntegrationCommand(Id, UserId, Attempt, [.. Awaiting]), new AccountClosureResend(Id, Attempt, steps.ResendAfter)];
    }

    private async Task RejectAsync(string reply, IAccountClosureSteps steps, TimeProvider clock, ILogger logger, CancellationToken ct)
    {
        MoveTo(AccountClosureState.Rejected, reply, clock, logger);
        Awaiting = [];
        FinishedAt = StateChangedAt;
        await steps.RejectAsync(Id, UserId, Reason!, StartedAt, StateChangedAt, ct);
    }

    private bool TryCheckIn(string participant, Guid attempt, string reply, AccountClosureState phase, ILogger logger)
    {
        if (!Accepts(reply, logger, phase))
            return false;

        if (attempt != Attempt)
        {
            LogStale(logger, Id, reply, participant, attempt, Attempt);
            return false;
        }

        if (!Awaiting.Contains(participant, StringComparer.Ordinal))
        {
            LogNotAwaited(logger, Id, reply, participant, State);
            return false;
        }

        Awaiting = [.. Awaiting.Where(waiting => !waiting.Equals(participant, StringComparison.Ordinal))];
        LogCheckedIn(logger, Id, participant, reply, Awaiting.Count);
        return true;
    }

    private bool Accepts(string reply, ILogger logger, params AccountClosureState[] from)
    {
        AccountClosureTrace.Mark(Id);
        if (Array.IndexOf(from, State) >= 0)
            return true;

        LogIgnored(logger, Id, reply, State);
        return false;
    }

    private void MoveTo(AccountClosureState to, string reply, TimeProvider clock, ILogger logger)
    {
        AccountClosureState was = State;
        State = to;
        StateChangedAt = clock.GetUtcNow();
        LogMoved(logger, Id, was, to, reply);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Account closure {ClosureId}: the orchestrator moves from {From} to {To} after {Reply}")]
    private static partial void LogMoved(ILogger logger, Guid closureId, AccountClosureState from, AccountClosureState to, string reply);

    [LoggerMessage(Level = LogLevel.Information, Message = "Account closure {ClosureId}: participant {Participant} answered {Reply}, {Pending} still pending")]
    private static partial void LogCheckedIn(ILogger logger, Guid closureId, string participant, string reply, int pending);

    [LoggerMessage(Level = LogLevel.Information, Message = "Account closure {ClosureId}: the orchestrator ignores {Reply} because it is {State}")]
    private static partial void LogIgnored(ILogger logger, Guid closureId, string reply, AccountClosureState state);

    [LoggerMessage(Level = LogLevel.Information, Message = "Account closure {ClosureId}: the orchestrator ignores {Reply} from {Participant} because it does not wait for it while {State}")]
    private static partial void LogNotAwaited(ILogger logger, Guid closureId, string reply, string participant, AccountClosureState state);

    [LoggerMessage(Level = LogLevel.Information, Message = "Account closure {ClosureId}: the orchestrator ignores {Reply} from {Participant} for attempt {Attempt}; it waits for attempt {Current}")]
    private static partial void LogStale(ILogger logger, Guid closureId, string reply, string participant, Guid attempt, Guid current);

    [LoggerMessage(Level = LogLevel.Information, Message = "Account closure {ClosureId}: still {State}, the orchestrator asks [{Awaiting}] again")]
    private static partial void LogResent(ILogger logger, Guid closureId, AccountClosureState state, string awaiting);

    [LoggerMessage(Level = LogLevel.Information, Message = "Account closure {ClosureId}: saved before this start while {State}, the orchestrator resumes it with participants [{Participants}]")]
    private static partial void LogResumed(ILogger logger, Guid closureId, AccountClosureState state, string participants);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Account closure {ClosureId}: no closure with this id, the orchestrator ignores {Reply}")]
    private static partial void LogUnknown(ILogger logger, Guid closureId, string reply);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Account closure {ClosureId} is overdue: still {State} after {After}, waiting for [{Awaiting}]")]
    private static partial void LogOverdue(ILogger logger, Guid closureId, AccountClosureState state, string awaiting, TimeSpan after);
}

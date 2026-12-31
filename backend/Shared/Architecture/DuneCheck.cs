namespace TemplateApp.Shared.Architecture;

public enum DuneCheck
{
    IdempotentPost,
    ReadSliceLoadsEntity,
    MediatorEndpoint,
    TransactionOwner,
    OwnedResourceAccess,
    ConcurrencyToken,
    ClosureParticipant,
    MigrationTypeChange,
}

namespace TemplateApp.Infrastructure.Messaging.Bus;

public sealed class MessageStoreUnavailableException : Exception
{
    public MessageStoreUnavailableException()
    {
    }

    public MessageStoreUnavailableException(string message)
        : base(message)
    {
    }

    public MessageStoreUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

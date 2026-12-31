using System.Collections.Concurrent;

namespace TemplateApp.Tests.Messaging;

internal sealed class ConsumerScript
{
    private readonly ConcurrentQueue<Guid> _calls = new();

    public int FailuresLeft { get; set; }

    public int FailuresAfterTheEffectLeft { get; set; }

    public IReadOnlyList<Guid> Calls => _calls.ToArray();

    public void Called(Guid messageId) => _calls.Enqueue(messageId);
}

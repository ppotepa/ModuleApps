namespace Modules;

/// <summary>Delivers an event to one declared subscriber so durable publishers can checkpoint recipients separately.</summary>
public interface IRecipientPublisher<E> where E : IEvent
{
    IReadOnlyList<string> Recipients { get; }
    Task PublishToAsync(string recipient, E message, CancellationToken ct);
}

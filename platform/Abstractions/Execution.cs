namespace Modules;

/// <summary>Explicit opt-in. Replicas share no required process-local state.</summary>
public interface IStatelessModule : IAppModule;
public interface IPartitionedMessage : IMessage { string PartitionKey { get; } }
public interface IBroadcastEvent : IEvent;
public interface IIdempotentCommand<T> : ICommand<T> { string IdempotencyKey { get; } }

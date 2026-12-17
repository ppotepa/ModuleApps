using Microsoft.Extensions.DependencyInjection;

namespace Modules;

public interface IMessage;
public interface IRequest : IMessage;
public interface IRequest<T> : IRequest;
public interface IQuery<T> : IRequest<T>;
public interface ICommand<T> : IRequest<T>;
public interface IEvent : IMessage;
public interface IClient<Q, T> where Q : IRequest<T>
{
    Task<T> SendAsync(Q request, CancellationToken ct);
}
public interface IHandler<Q, T> where Q : IRequest<T>
{
    Task<T> HandleAsync(Q request, CancellationToken ct);
}
public interface IPublisher<E> where E : IEvent
{
    Task PublishAsync(E message, CancellationToken ct);
}
public interface ISubscriber<E> where E : IEvent
{
    Task OnAsync(E message, CancellationToken ct);
}
public readonly record struct CheckResult(bool Passed, string Code);
public interface ICheck { Task<CheckResult> CheckAsync(CancellationToken ct); }
public interface IStartupCheck : ICheck;
public interface IReadinessCheck : ICheck;
public interface IApplicationModule
{
    void Configure(IServiceCollection services);
}

public sealed class ModuleError(string code) : Exception(code);
public sealed class AppModuleAttribute(string id, string version) : Attribute
{
    public string Id => id;
    public string Version => version;
}
public sealed class OperationAttribute(string id, int version, string description) : Attribute
{
    public string Key => $"{id}@{version}";
    public string Description => description;
    public int TimeoutMs { get; init; } = 25000;
    public string[] Errors { get; init; } = [];
    public string Example { get; init; } = "{}";
}
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public abstract class Binding(string kind, Type message, Type? implementation = null) : Attribute
{
    public string Kind => kind;
    public Type Message => message;
    public Type? Implementation => implementation;
}
public sealed class HandlesAttribute<Q, T, H>() : Binding("handles", typeof(Q), typeof(H))
    where Q : IRequest<T> where H : class, IHandler<Q, T>;
public sealed class RequiresAttribute<Q>() : Binding("requires", typeof(Q)) where Q : IRequest;
public sealed class PublishesAttribute<E>() : Binding("publishes", typeof(E)) where E : IEvent;
public sealed class SubscribesAttribute<E, H>() : Binding("subscribes", typeof(E), typeof(H)) where E : IEvent where H : ISubscriber<E>;
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public abstract class Probe(string id, Type type, bool startup) : Attribute
{
    public string Id => id;
    public Type Type => type;
    public bool Startup => startup;
}
public sealed class StartupCheckAttribute<T>(string id) : Probe(id, typeof(T), true) where T : IStartupCheck;
public sealed class ReadinessCheckAttribute<T>(string id) : Probe(id, typeof(T), false) where T : IReadinessCheck;

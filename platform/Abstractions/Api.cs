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

public interface IAppModule
{
    void Register(IModuleBuilder builder);
}

public interface IModuleBuilder
{
    IFeatureCollection Features => throw new NotSupportedException("Feature registration requires a compatible runtime");
    IModuleBuilder WithIdentity(string id, string version);
    IServiceCollection Services { get; }
    IMessageBuilder Messages { get; }
    IHealthBuilder Health { get; }
}

public interface IMessageBuilder
{
    IMessageBuilder Handle<Q, T, H>() where Q : IRequest<T> where H : class, IHandler<Q, T>;
    IMessageBuilder Require<Q>() where Q : IRequest;
    IMessageBuilder Publish<E>() where E : IEvent;
    IMessageBuilder Subscribe<E, H>() where E : IEvent where H : class, ISubscriber<E>;
}

public interface IHealthBuilder
{
    IHealthBuilder AddStartupCheck<H>(string id) where H : class, IStartupCheck;
    IHealthBuilder AddReadinessCheck<H>(string id) where H : class, IReadinessCheck;
}

public sealed class ModuleError(string code) : Exception(code);
public sealed class OperationAttribute(string id, int version, string description) : Attribute
{
    public string Key => $"{id}@{version}";
    public string Description => description;
    public int TimeoutMs { get; init; } = 25000;
    public string[] Errors { get; init; } = [];
    public string Example { get; init; } = "{}";
}

using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Modules;
using Runtime;

namespace ModuleTesting;

public sealed class ModuleTest(IAppModule module) : IDisposable
{
    public static ModuleTest ForFeature<T>() where T : IFeature, new() => new(new Fixture<T>());

    private sealed class Fixture<T> : IAppModule where T : IFeature, new()
    {
        public void Register(IModuleBuilder builder)
            => builder.WithIdentity("test.feature", "1").Features.Add<T>();
    }

    private readonly Composition app = new(module);
    private readonly List<Action<IServiceCollection>> setup = [];
    private readonly ConcurrentQueue<IMessage> messages = new();
    private Unit Unit => app.Units.Single();
    public IEnumerable<T> Recorded<T>() where T : IMessage => messages.OfType<T>();
    public T Resolve<T>() where T : notnull => Unit.Services.GetRequiredService<T>();
    public ModuleTest WithClock(TimeProvider clock)
    {
        setup.Add(s => s.AddSingleton(clock));
        return this;
    }
    public ModuleTest Mock<Q, T>(Func<Q, T> respond) where Q : IRequest<T>
    {
        setup.Add(s => s.AddSingleton<IClient<Q, T>>(new FakeClient<Q, T>(messages, respond)));
        return this;
    }
    public ModuleTest Observe<E>() where E : IEvent
    {
        setup.Add(s => s.AddSingleton<IPublisher<E>>(new Recorder<E>(messages)));
        setup.Add(s => s.AddSingleton<IRecipientPublisher<E>>(
            new RecipientRecorder<E>(messages, ["test-subscriber"])));
        return this;
    }
    public ModuleTest MockRecipients<E>(IReadOnlyList<string> recipients,
        Func<string, E, CancellationToken, Task> deliver) where E : IEvent
    {
        setup.Add(s => s.AddSingleton<IRecipientPublisher<E>>(new FakeRecipientPublisher<E>(recipients, deliver)));
        return this;
    }
    public async Task StartAsync()
    {
        app.BindLocalTransport();
        Unit.Build(app, s => setup.ForEach(f => f(s)));
        foreach (var p in Unit.Checks.OrderByDescending(c => c.Startup))
        {
            var result = await ((ICheck)Unit.Services.GetRequiredService(p.Type)).CheckAsync(CancellationToken.None);
            if (!result.Passed) throw new InvalidOperationException(result.Code);
        }
        foreach (var r in Unit.Routes.Where(r => r.Kind == "handles")) app.Handlers.Add(r.Message, Unit);
        app.Ready = () => true;
    }
    public Task<T> SendAsync<Q, T>(Q request, CancellationToken ct = default) where Q : IRequest<T>
        => new Client<Q, T>(app).SendAsync(request, ct);
    public void Dispose() => app.Dispose();

    private sealed class FakeClient<Q, T>(ConcurrentQueue<IMessage> log, Func<Q, T> respond) : IClient<Q, T> where Q : IRequest<T>
    {
        public Task<T> SendAsync(Q request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            log.Enqueue(request);
            return Task.FromResult(respond(request));
        }
    }
    private sealed class Recorder<E>(ConcurrentQueue<IMessage> log) : IPublisher<E> where E : IEvent
    {
        public Task PublishAsync(E message, CancellationToken ct)
        {
            log.Enqueue(message);
            return Task.CompletedTask;
        }
    }

    private sealed class RecipientRecorder<E>(ConcurrentQueue<IMessage> log, IReadOnlyList<string> recipients)
        : IRecipientPublisher<E> where E : IEvent
    {
        public IReadOnlyList<string> Recipients { get; } = recipients;
        public Task PublishToAsync(string recipient, E message, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            log.Enqueue(message);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeRecipientPublisher<E>(IReadOnlyList<string> recipients,
        Func<string, E, CancellationToken, Task> deliver) : IRecipientPublisher<E> where E : IEvent
    {
        public IReadOnlyList<string> Recipients { get; } = recipients;
        public Task PublishToAsync(string recipient, E message, CancellationToken ct)
            => deliver(recipient, message, ct);
    }
}

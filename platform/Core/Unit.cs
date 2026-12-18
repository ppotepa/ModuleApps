using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Modules;

namespace Runtime;

internal sealed class Unit
{
    internal bool Required { get; set; } = true;
    internal volatile bool Available = true;
    internal readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> Traffic = new();
    internal readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> LastTrace = new();
    internal void Record(string source, string operation)
    {
        var key = source + "/" + operation;
        Traffic.AddOrUpdate(key, 1, (_, n) => n + 1);
        if (CallScope.Current is { } call) LastTrace[key] = call.TraceId;
    }

    internal readonly WorkTracker Work = new();
    internal bool Stateless { get; }
    internal int[] Nodes { get; set; } = [0];
    internal int Node { get; set; }
    internal bool Registers<T>() => registrations.Any(d => d.ServiceType == typeof(T));
    public ModuleIdentity Info { get; }
    internal ModuleAddress Address { get; set; }
    public Binding[] Routes { get; }
    public Probe[] Checks { get; }
    private readonly IServiceCollection registrations;
    public ServiceProvider Services { get; private set; } = null!;

    public Unit(IAppModule module)
    {
        Stateless = module is IStatelessModule;
        var builder = new ModuleBuilder();
        module.Register(builder);
        Info = builder.Identity ?? throw new InvalidOperationException($"Missing identity for {module.GetType().Name}");
        Address = new ModuleAddress(Info.Id, "inproc", Info.Id);
        Routes = builder.Routes.ToArray();
        Checks = builder.Checks.ToArray();
        registrations = builder.Services;
        if (Checks.GroupBy(p => p.Id).Any(g => g.Count() > 1))
            throw new InvalidOperationException($"Duplicate check in {Info.Id}");
        if (Routes.GroupBy(r => (r.Kind, r.Message, r.Implementation)).Any(g => g.Count() > 1))
            throw new InvalidOperationException($"Duplicate message registration in {Info.Id}");
    }

    public void Build(Composition app, Action<IServiceCollection>? overrides = null)
        => Services = ModuleServices.Build(this, app, registrations, overrides);

    public static Type? Reply(Type msg) => msg.GetInterfaces()
        .SingleOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequest<>))?.GenericTypeArguments[0];

    public static OperationAttribute Op(Type msg) => msg.GetCustomAttribute<OperationAttribute>()
        ?? throw new InvalidOperationException($"Missing operation: {msg.Name}");
}

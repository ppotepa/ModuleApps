using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Modules;

namespace Runtime;

internal sealed class Unit
{
    public ModuleIdentity Info { get; }
    public Binding[] Routes { get; }
    public Probe[] Checks { get; }
    private readonly IServiceCollection registrations;
    public ServiceProvider Services { get; private set; } = null!;

    public Unit(IAppModule module)
    {
        var builder = new ModuleBuilder();
        module.Register(builder);
        Info = builder.Identity ?? throw new InvalidOperationException($"Missing identity for {module.GetType().Name}");
        Routes = builder.Routes.ToArray();
        Checks = builder.Checks.ToArray();
        registrations = builder.Services;
        if (Checks.GroupBy(p => p.Id).Any(g => g.Count() > 1))
            throw new InvalidOperationException($"Duplicate check in {Info.Id}");
        if (Routes.GroupBy(r => (r.Kind, r.Message, r.Implementation)).Any(g => g.Count() > 1))
            throw new InvalidOperationException($"Duplicate message registration in {Info.Id}");
    }

    public void Build(Composition app, Action<IServiceCollection>? overrides = null)
    {
        IServiceCollection services = new ServiceCollection();
        foreach (var registration in registrations) services.Add(registration);
        if (services.Any(s => s.ServiceType.IsGenericType &&
            new[] { typeof(IClient<,>), typeof(IPublisher<>), typeof(IHandler<,>), typeof(ISubscriber<>) }.Contains(s.ServiceType.GetGenericTypeDefinition())))
            throw new InvalidOperationException($"Module {Info.Id}: declare messages through builder.Messages");
        services.AddSingleton<IAvailability>(app);
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        foreach (var route in Routes)
        {
            Type msg = route.Message;
            if (route.Kind is "handles" or "requires")
            {
                Type[] args = [msg, Reply(msg)!];
                if (route.Kind == "handles")
                    services.AddSingleton(typeof(IHandler<,>).MakeGenericType(args), route.Implementation!);
                else
                    services.AddSingleton(typeof(IClient<,>).MakeGenericType(args),
                        _ => Activator.CreateInstance(typeof(Client<,>).MakeGenericType(args), app)!);
            }
            else if (route.Kind == "publishes")
                services.AddSingleton(typeof(IPublisher<>).MakeGenericType(msg), _ => Activator.CreateInstance(typeof(Publisher<>).MakeGenericType(msg), app)!);
            else services.AddSingleton(typeof(ISubscriber<>).MakeGenericType(msg), route.Implementation!);
        }
        foreach (var check in Checks) services.AddSingleton(check.Type);
        overrides?.Invoke(services);
        Services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    public static Type? Reply(Type msg) => msg.GetInterfaces()
        .SingleOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequest<>))?.GenericTypeArguments[0];

    public static OperationAttribute Op(Type msg) => msg.GetCustomAttribute<OperationAttribute>()
        ?? throw new InvalidOperationException($"Missing operation: {msg.Name}");

    public object Manifest()
    {
        string[] Keys(string kind) => Routes.Where(r => r.Kind == kind).Select(r => Op(r.Message).Key).Order().ToArray();
        return new
        {
            id = Info.Id,
            version = Info.Version,
            manifestVersion = 1,
            handles = Keys("handles"),
            requires = Keys("requires"),
            publishes = Keys("publishes"),
            subscribes = Keys("subscribes"),
            checks = Checks.Select(c => new { id = c.Id, phase = c.Startup ? "startup" : "readiness" })
        };
    }
}

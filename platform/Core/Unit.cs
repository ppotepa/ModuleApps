using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Modules;

namespace Runtime;

internal sealed class Unit(IApplicationModule module)
{
    public readonly AppModuleAttribute Info = module.GetType().GetCustomAttribute<AppModuleAttribute>()!;
    public readonly Binding[] Routes = module.GetType().GetCustomAttributes<Binding>().ToArray();
    public readonly Probe[] Checks = module.GetType().GetCustomAttributes<Probe>().ToArray();
    public ServiceProvider Services { get; private set; } = null!;

    public void Build(Composition app, Action<IServiceCollection>? overrides = null)
    {
        var services = new ServiceCollection();
        module.Configure(services);
        if (services.Any(s => s.ServiceType.IsGenericType &&
            new[] { typeof(IClient<,>), typeof(IPublisher<>), typeof(IHandler<,>), typeof(ISubscriber<>) }.Contains(s.ServiceType.GetGenericTypeDefinition())))
            throw new InvalidOperationException($"Module {Info.Id}: declare messages with attributes");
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

using Microsoft.Extensions.DependencyInjection;
using Modules;

namespace Runtime;

internal static class ModuleServices
{
    internal static ServiceProvider Build(Unit unit, Composition app, IServiceCollection registrations,
        Action<IServiceCollection>? overrides)
    {
        IServiceCollection services = new ServiceCollection();
        foreach (var registration in registrations) services.Add(registration);
        if (services.Any(s => s.ServiceType.IsGenericType &&
            new[] { typeof(IClient<,>), typeof(IPublisher<>), typeof(IRecipientPublisher<>),
                typeof(IHandler<,>), typeof(ISubscriber<>) }.Contains(s.ServiceType.GetGenericTypeDefinition())))
            throw new InvalidOperationException($"Module {unit.Info.Id}: declare messages through builder.Messages");
        services.AddSingleton<IAvailability>(app);
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        foreach (var route in unit.Routes)
        {
            Type msg = route.Message;
            if (route.Kind is "handles" or "requires")
            {
                Type[] args = [msg, Unit.Reply(msg)!];
                if (route.Kind == "handles")
                    services.AddSingleton(typeof(IHandler<,>).MakeGenericType(args), route.Implementation!);
                else
                    services.AddSingleton(typeof(IClient<,>).MakeGenericType(args),
                        _ => Activator.CreateInstance(typeof(Client<,>).MakeGenericType(args), app, unit.Info.Id)!);
            }
            else if (route.Kind == "publishes")
            {
                var publisher = Activator.CreateInstance(typeof(Publisher<>).MakeGenericType(msg), app, unit.Info.Id)!;
                services.AddSingleton(typeof(IPublisher<>).MakeGenericType(msg), _ => publisher);
                services.AddSingleton(typeof(IRecipientPublisher<>).MakeGenericType(msg), _ => publisher);
            }
            else services.AddSingleton(typeof(ISubscriber<>).MakeGenericType(msg), route.Implementation!);
        }
        foreach (var check in unit.Checks) services.AddSingleton(check.Type);
        overrides?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}

using Microsoft.Extensions.DependencyInjection;
using Modules;

namespace Runtime;

public sealed class Composition(params IApplicationModule[] modules) : IDisposable, IAvailability
{
    internal Unit[] Units { get; } = modules.Select(m => new Unit(m)).ToArray();
    public Func<bool> Ready { get; set; } = () => false;

    bool IAvailability.Ready => Ready();
    internal Dictionary<Type, Unit> Handlers { get; } = new();
    internal Dictionary<Type, Unit[]> Subscribers { get; } = new();
    public IEnumerable<T> Extensions<T>() where T : class =>
        Units.SelectMany(u => u.Services.GetServices<T>());

    public void Build(Dictionary<string, string> expected)
    {
        var installed = Units.ToDictionary(u => u.Info.Id, u => u.Info.Version);
        foreach (var id in installed.Keys.Union(expected.Keys))
            if (!installed.ContainsKey(id) || !expected.ContainsKey(id) || expected[id] != installed[id])
                throw new InvalidOperationException($"Missing or incompatible module: {id}");
        var routes = Units.SelectMany(u => u.Routes).ToArray();
        foreach (var group in routes.GroupBy(r => Unit.Op(r.Message).Key))
        {
            var provider = typeof(IEvent).IsAssignableFrom(group.First().Message) ? "publishes" : "handles";
            if (group.Select(r => r.Message).Distinct().Count() != 1 || group.Count(r => r.Kind == provider) != 1)
                throw new InvalidOperationException($"Invalid provider: {group.Key}");
        }
        foreach (var unit in Units)
        {
            foreach (var r in unit.Routes.Where(r => r.Kind == "handles")) Handlers.Add(r.Message, unit);
            if (unit.Checks.GroupBy(p => p.Id).Any(g => g.Count() > 1))
                throw new InvalidOperationException($"Duplicate check in {unit.Info.Id}");
            unit.Build(this);
        }
        foreach (var message in routes.Where(r => r.Kind == "publishes").Select(r => r.Message))
            Subscribers[message] = Units.Where(u => u.Routes.Any(r => r.Message == message && r.Kind == "subscribes")).ToArray();
    }

    public void Export(string root) => ManifestWriter.Export(root, Units);
    public void Dispose()
    {
        foreach (var unit in Units.Reverse()) unit.Services?.Dispose();
    }
}

using System.Text.Json;
using Modules.Hosting.Ipc;
using Runtime;

namespace Modules.Hosting;

public sealed class ModuleCollection
{
    internal ModuleCollection() { }
    private readonly List<Registration> entries = [];
    private Registration Last => entries.LastOrDefault() ?? throw new InvalidOperationException("Add a module first");

    public ModuleCollection Optional() { Last.Required = false; return this; }
    public ModuleCollection Required() { Last.Required = true; return this; }
    public ModuleCollection WithSecret(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Last.Environment.Add(name);
        return this;
    }

    public ModuleCollection Add<T>() where T : IAppModule, new()
    {
        entries.Add(new(new T(), [], true));
        return this;
    }

    public ModuleCollection Add(IAppModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        entries.Add(new(module, [], false));
        return this;
    }

    // Configuration values travel over the worker's inherited stdin, never its command line.
    public ModuleCollection AddConfigured<T>(params object?[] arguments) where T : IAppModule
    {
        var values = arguments.Select(value => JsonSerializer.SerializeToElement(value)).ToArray();
        entries.Add(new(WorkerModule.Activate(typeof(T), values), values, true));
        return this;
    }

    internal Composition Compose(Deployment deployment, Dictionary<string,string> expected,
        HashSet<string> isolated, bool worker)
    {
        var modes = deployment.Features ?? [];
        var remaining = modes.Keys.ToHashSet(StringComparer.Ordinal);
        var units = new List<Unit>();
        foreach (var entry in entries.ToArray())
        {
            bool Include(ModuleIdentity owner, FeatureDefinition feature, Type type)
            {
                var key = owner.Id + "/" + feature.Id;
                if (!modes.TryGetValue(key, out var mode)) return true;
                remaining.Remove(key);
                if (mode == "inline") return true;
                if (mode == "disabled") return false;
                var remote = mode == "expose" || RemoteExecution.IsEndpoint(mode);
                if (remote && (!feature.Stateless || feature.Routes.Length == 0 || feature.Routes.Any(r => r.Kind != "handles")))
                    throw new InvalidDataException($"Remote feature must be a stateless request handler: {key}");
                if ((!remote && mode != "process") || !feature.Isolatable)
                    throw new InvalidDataException($"Unsupported placement for {key}");
                if (worker) return false;

                var id = owner.Id + "." + feature.Id;
                if (!expected.TryAdd(id, owner.Version)) throw new InvalidDataException($"Feature ID collision: {id}");
                var wrapper = (feature.Stateless ? typeof(StatelessSlice<>) : typeof(Slice<>)).MakeGenericType(type);
                JsonElement[] values = [JsonSerializer.SerializeToElement(id), JsonSerializer.SerializeToElement(owner.Version)];
                var child = new Registration(WorkerModule.Activate(wrapper, values), values, true) { Required = entry.Required };
                child.Environment.UnionWith(entry.Environment);
                entries.Add(child);
                if (!remote) isolated.Add(id);
                return false;
            }
            units.Add(new Unit(entry.Module, Include) { Required = entry.Required });
        }
        if (!worker && remaining.Count != 0)
            throw new InvalidDataException("Unknown features: " + string.Join(", ", remaining));
        foreach (var child in entries.Skip(units.Count).ToArray())
            units.Add(new Unit(child.Module) { Required = child.Required });
        return new Composition(units);
    }

    private class Slice<T>(string id, string version) : IAppModule where T : IIsolatedFeature, new()
    {
        public void Register(IModuleBuilder builder) => builder.WithIdentity(id, version).Features.Add<T>();
    }

    private sealed class StatelessSlice<T>(string id, string version) : Slice<T>(id, version), IStatelessModule
        where T : IStatelessFeature, new();

    internal IReadOnlyList<Registration> Entries => entries;
    internal sealed record Registration(IAppModule Module, JsonElement[] Arguments, bool CanIsolate)
    {
        internal bool Required { get; set; } = true;
        internal HashSet<string> Environment { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}

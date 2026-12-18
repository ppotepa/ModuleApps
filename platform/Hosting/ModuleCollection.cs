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

    internal Composition Compose()
    {
        var app = new Composition(entries.Select(e => e.Module).ToArray());
        for (var i = 0; i < entries.Count; i++) app.Units[i].Required = entries[i].Required;
        return app;
    }

    internal IReadOnlyList<Registration> Entries => entries;
    internal sealed record Registration(IAppModule Module, JsonElement[] Arguments, bool CanIsolate)
    {
        internal bool Required { get; set; } = true;
        internal HashSet<string> Environment { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}

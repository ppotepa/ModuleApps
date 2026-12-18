using System.Reflection;
using System.Text.Json;
using Modules;
using Runtime;

namespace Modules.Hosting.Ipc;

// Only the local implementations and the contracts they consume are needed by ModuleHost.
internal sealed record WorkerPlan(int Node, int Parent, string Launch, string Release, int MaxDepth, MessageLimits Limits,
    Deployment Deployment, string[] Groups, WorkerModule[] Modules, Guid[] Contracts, Dictionary<string, int> ErrorCodes, string[] Extensions)
{
    internal void Validate(Composition composition)
    {
        var assemblies = ManifestWriter.ContractAssemblies(composition.Local.ToArray());
        if (!Contracts.SequenceEqual(assemblies.Select(a => a.ManifestModule.ModuleVersionId)))
            throw new InvalidDataException("Worker contract assembly mismatch");
        foreach (var unit in composition.Local)
        {
            var specification = Modules.Single(m => m.Id == unit.Info.Id);
            var actual = unit.Routes.Select(r => new WorkerRoute(r.Kind, r.Message.AssemblyQualifiedName!,
                r.Message.Assembly.ManifestModule.ModuleVersionId)).ToHashSet();
            if (specification.Implementation == null || !actual.SetEquals(specification.Routes))
                throw new InvalidDataException($"Incompatible local contracts for {unit.Info.Id}");
        }
    }
}

internal sealed record WorkerRoute(string Kind, string Message, Guid AssemblyId);

internal sealed record WorkerModule(string Id, string Version, bool Required, string? Implementation,
    Guid? AssemblyId, JsonElement[] Arguments, WorkerRoute[] Routes)
{
    internal IAppModule Create()
    {
        if (Implementation == null) return new Remote(this);
        var type = Type.GetType(Implementation, throwOnError: true)!;
        if (type.Assembly.ManifestModule.ModuleVersionId != AssemblyId)
            throw new InvalidDataException($"Incompatible implementation for {Id}");
        return Activate(type, Arguments);
    }

    internal static IAppModule Activate(Type type, JsonElement[] arguments)
    {
        if (!typeof(IAppModule).IsAssignableFrom(type)) throw new InvalidDataException($"Invalid module {type}");
        var constructor = type.GetConstructors().SingleOrDefault(c => c.GetParameters().Length == arguments.Length)
            ?? type.GetConstructors().SingleOrDefault(c =>
            c.GetParameters().Length >= arguments.Length && c.GetParameters().Skip(arguments.Length).All(p => p.IsOptional))
            ?? throw new InvalidOperationException($"Use AddConfigured with constructor arguments for {type.Name}");
        var values = constructor.GetParameters().Select((p, index) => index < arguments.Length
            ? arguments[index].Deserialize(p.ParameterType) : p.DefaultValue).ToArray();
        return (IAppModule)constructor.Invoke(values);
    }

    private sealed class Remote(WorkerModule module) : IAppModule
    {
        public void Register(IModuleBuilder builder)
        {
            builder.WithIdentity(module.Id, module.Version);
            foreach (var route in module.Routes)
            {
                var message = Type.GetType(route.Message, throwOnError: true)!;
                if (message.Assembly.ManifestModule.ModuleVersionId != route.AssemblyId)
                    throw new InvalidDataException($"Incompatible contract {route.Message}");
                ((Runtime.ModuleBuilder)builder).Routes.Add(new Binding(route.Kind, message));
            }
        }
    }
}

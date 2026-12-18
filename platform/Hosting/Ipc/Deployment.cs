using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Hosting;
using Runtime;

namespace Modules.Hosting.Ipc;

internal sealed record Placement(int Replicas = 1, int MinimumReady = 1, int? MaxReplicas = null,
    string Routing = "round-robin", int TargetConcurrency = 0, int ScaleUpSeconds = 2,
    int ScaleDownSeconds = 60, int DrainSeconds = 15, int StuckSeconds = 0,
    int QueryRetries = 1, int FailureThreshold = 3, int BreakSeconds = 10,
    int MaxConcurrency = 32, int QueueCapacity = 256, Dictionary<string,int>? Operations = null)
{
    internal int Capacity => MaxReplicas ?? Replicas;
    internal void Validate(Unit unit)
    {
        if (Replicas < 1 || Capacity < Replicas || Capacity > 64 || MinimumReady < 1 || MinimumReady > Replicas
            || TargetConcurrency < 0 || ScaleUpSeconds < 1 || ScaleDownSeconds < 1 || DrainSeconds < 1
            || StuckSeconds < 0 || QueryRetries is < 0 or > 3 || FailureThreshold < 1 || BreakSeconds < 1
            || MaxConcurrency is < 1 or > 65536 || QueueCapacity is < 0 or > 1000000
            || Routing is not ("round-robin" or "least-loaded" or "partition"))
            throw new InvalidDataException($"Invalid placement for {unit.Info.Id}");
        if (Capacity > 1 && (!unit.Stateless || unit.Registers<IHostedService>()))
            throw new InvalidDataException($"{unit.Info.Id} requires IStatelessModule without background services for replication");
        foreach (var (key, count) in Operations ?? [])
            if (count < 1 || !unit.Routes.Any(r => (r.Kind is "handles" or "subscribes") && Unit.Op(r.Message).Key == key))
                throw new InvalidDataException($"Invalid bulkhead {key}");
    }
}

internal sealed record Deployment(Dictionary<string, Placement> Modules, Dictionary<string,string>? Features = null)
{
    internal static Deployment Load(string? path)
    {
        if (path == null) return new(new Dictionary<string, Placement>());
        var result = JsonSerializer.Deserialize<Deployment>(File.ReadAllText(path),
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow })
            ?? throw new InvalidDataException("Invalid deployment");
        ArgumentNullException.ThrowIfNull(result.Modules);
        return result;
    }

    internal void Validate(Composition app, HashSet<string> isolated)
    {
        foreach (var (name, policy) in Modules)
        {
            var unit = app.Units.SingleOrDefault(u => u.Info.Id == name)
                ?? throw new InvalidDataException($"Unknown deployment module: {name}");
            ArgumentNullException.ThrowIfNull(policy);
            policy.Validate(unit);
            isolated.Add(name);
        }
        if (Modules.Values.Sum(p => p.Capacity) > 256)
            throw new InvalidDataException("Deployment exceeds 256 worker slots");
    }
}

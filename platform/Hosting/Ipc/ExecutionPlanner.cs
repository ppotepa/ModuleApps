using System.Security.Cryptography;
using System.Text;
using Runtime;

namespace Modules.Hosting.Ipc;

internal sealed record WorkerGroup(int Node, Unit[] Members, int Replica, Placement Policy)
{
    internal string InstanceId => $"{Name}/{Replica:D2}";
    internal bool Required => Members.Any(u => u.Required);
    internal string Name => string.Join("+", Members.Select(u => u.Info.Id));
}

internal static class ExecutionPlanner
{
    internal static WorkerGroup[] Assign(Composition app, HashSet<string> isolated, Deployment deployment)
    {
        var units = app.Units.ToDictionary(u => u.Info.Id);
        var workers = new List<WorkerGroup>();
        foreach (var group in isolated.Order(StringComparer.Ordinal))
        {
            var members = group.Split('+', StringSplitOptions.TrimEntries).Select(id =>
            {
                if (!units.Remove(id, out var unit))
                    throw new InvalidOperationException($"Unknown or repeated worker module: {id}");
                return unit;
            }).ToArray();
            var policy = deployment.Modules.GetValueOrDefault(group) ?? new Placement();
            var nodes = Enumerable.Range(workers.Count + 1, policy.Capacity).ToArray();
            foreach (var unit in members)
            {
                unit.Nodes = nodes;
                unit.Node = nodes.Contains(app.Node) ? app.Node : nodes[0];
            }
            for (var i = 0; i < nodes.Length; i++)
                workers.Add(new(nodes[i], members, i+1, policy));
        }
        return workers.ToArray();
    }

    internal static string Fingerprint(Composition app)
    {
        var signature = app.MaxDepth + "|" + string.Join("|", app.Units.Select(u =>
            $"{u.Info.Id}:{u.Info.Version}:{u.Node}:{u.Required}:" + string.Join(",", u.Routes.Select(r =>
                $"{r.Kind}:{Unit.Op(r.Message).Key}:{r.Message.Assembly.ManifestModule.ModuleVersionId}"))));
        signature += "|" + string.Join(",", ManifestWriter.ContractAssemblies(app.Units)
            .Select(a => a.ManifestModule.ModuleVersionId));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(signature)));
    }
}

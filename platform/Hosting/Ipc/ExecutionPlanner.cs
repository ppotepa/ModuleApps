using System.Security.Cryptography;
using System.Text;
using Runtime;

namespace Modules.Hosting.Ipc;

internal sealed record WorkerGroup(int Node, Unit[] Members)
{
    internal bool Required => Members.Any(u => u.Required);
    internal string Name => string.Join("+", Members.Select(u => u.Info.Id));
}

internal static class ExecutionPlanner
{
    internal static WorkerGroup[] Assign(Composition app, HashSet<string> isolated)
    {
        var units = app.Units.ToDictionary(u => u.Info.Id);
        return isolated.Order(StringComparer.Ordinal).Select((group, i) =>
        {
            var members = group.Split('+', StringSplitOptions.TrimEntries).Select(id =>
            {
                if (!units.Remove(id, out var unit))
                    throw new InvalidOperationException($"Unknown or repeated worker module: {id}");
                unit.Node = i + 1;
                return unit;
            }).ToArray();
            return new WorkerGroup(i + 1, members);
        }).ToArray();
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

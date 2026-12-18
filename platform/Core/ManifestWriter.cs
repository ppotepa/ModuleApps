using System.Text.Json;
using System.Text.Json.Schema;
using Modules;

namespace Runtime;

internal static class ManifestWriter
{
    private static object Manifest(Unit unit)
    {
        string[] Keys(string kind) => unit.Routes.Where(r => r.Kind == kind).Select(r => Unit.Op(r.Message).Key).Order().ToArray();
        return new
        {
            id = unit.Info.Id,
            version = unit.Info.Version,
            manifestVersion = 1,
            required = unit.Required,
            execution = unit.Stateless ? "stateless" : "singleton",
            features = unit.Features.OrderBy(f => f.Id, StringComparer.Ordinal).Select(f =>
            {
                string[] Operations(string kind) => f.Routes.Where(r => r.Kind == kind)
                    .Select(r => Unit.Op(r.Message).Key).Distinct().Order(StringComparer.Ordinal).ToArray();
                return new { f.Id, f.Description, f.Isolatable, f.Stateless, handles = Operations("handles"), requires = Operations("requires"),
                    publishes = Operations("publishes"), subscribes = Operations("subscribes") };
            }),
            handles = Keys("handles"),
            requires = Keys("requires"),
            publishes = Keys("publishes"),
            subscribes = Keys("subscribes"),
            checks = unit.Checks.Select(c => new { id = c.Id, phase = c.Startup ? "startup" : "readiness" })
        };
    }

    internal static System.Reflection.Assembly[] ContractAssemblies(Unit[] units)
    {
        var roots = units.SelectMany(u => u.Routes).Select(r => r.Message.Assembly).Distinct();
        var pending = new Queue<System.Reflection.Assembly>(roots);
        var visited = new HashSet<System.Reflection.Assembly>();
        while (pending.TryDequeue(out var assembly))
        {
            if (!visited.Add(assembly)) continue;
            foreach (var reference in assembly.GetReferencedAssemblies())
                if (reference.Name?.EndsWith(".Contracts", StringComparison.Ordinal) == true)
                    pending.Enqueue(System.Reflection.Assembly.Load(reference));
        }
        return visited.OrderBy(a => a.GetName().Name, StringComparer.Ordinal).ToArray();
    }

    internal static void Export(string root, Unit[] Units)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        options.MakeReadOnly(true);
        void Write(string file, object data)
        {
            var path = Path.Combine(root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(data, options) + "\n");
        }
        Write("release.json", new
        {
            modules = Units.Select(unit => new { unit.Info.Id, unit.Info.Version, unit.Required }),
            contracts = ContractAssemblies(Units).Select(a => a.GetName())
                .Select(a => new { a.Name, version = a.Version!.ToString() })
        });
        Write("index.json", Units.Select(u => new
        {
            id = u.Info.Id,
            manifest = $"{u.Info.Id}/module.json",
            provides = u.Routes.Where(r => r.Kind is "handles" or "publishes").Select(r => Unit.Op(r.Message).Key)
        }));
        foreach (var unit in Units)
        {
            Write($"{unit.Info.Id}/module.json", Manifest(unit));
            var context = new List<string> { "# " + unit.Info.Id + " " + unit.Info.Version, "", "Use only these public operations. See ../contracts for JSON examples, schemas and errors.", "" };
            Write($"{unit.Info.Id}/dependencies.json", unit.Routes.Where(r => r.Kind is "requires" or "subscribes")
                .Select(r => new
                {
                    operation = Unit.Op(r.Message).Key,
                    provider = Units.Single(u => u.Routes
                    .Any(p => p.Message == r.Message && (p.Kind is "handles" or "publishes"))).Info.Id
                }));
            var api = new List<string> { "# " + unit.Info.Id + " API", "" };
            foreach (var route in unit.Routes)
            {
                var attr = Unit.Op(route.Message);
                var path = attr.Key.Split('@');
                api.Add($"## {route.Kind} {attr.Key}");
                api.Add(attr.Description);
                api.Add($"Request: {route.Message.FullName}. Response: {Unit.Reply(route.Message)?.FullName ?? "none"}.");
                api.Add($"Timeout: {attr.TimeoutMs} ms. Errors: {string.Join(", ", attr.Errors)}.");
                api.Add("Example: " + attr.Example);
                api.Add("");
                context.Add($"- {route.Kind} [{attr.Key}](../contracts/{path[0]}/v{path[1]}.json) {attr.Description}");
            }
            File.WriteAllText(Path.Combine(root, unit.Info.Id, "API.md"), string.Join("\n", api) + "\n");
            File.WriteAllText(Path.Combine(root, unit.Info.Id, "CONTEXT.md"), string.Join("\n", context) + "\n");
            foreach (var r in unit.Routes.Where(r => r.Kind is "handles" or "publishes"))
            {
                var op = Unit.Op(r.Message);
                var parts = op.Key.Split('@');
                var reply = Unit.Reply(r.Message);
                var isQuery = reply != null && typeof(IQuery<>).MakeGenericType(reply).IsAssignableFrom(r.Message);
                Write($"contracts/{parts[0]}/v{parts[1]}.json", new
                {
                    idempotent = isQuery,
                    runtimeErrors = new[] { "timeout", "unavailable" },
                    op.Key,
                    op.Description,
                    op.TimeoutMs,
                    op.Errors,
                    example = JsonSerializer.Deserialize(op.Example, r.Message, options),
                    sideEffects = reply != null && typeof(ICommand<>).MakeGenericType(reply).IsAssignableFrom(r.Message),
                    type = r.Message.FullName,
                    response = reply?.FullName,
                    kind = reply == null ? "event" : typeof(IQuery<>).MakeGenericType(reply).IsAssignableFrom(r.Message) ? "query" : "command",
                    inputSchema = options.GetJsonSchemaAsNode(r.Message),
                    outputSchema = reply == null ? null : options.GetJsonSchemaAsNode(reply)
                });
            }
        }
    }

}

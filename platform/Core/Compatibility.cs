using System.Text.Json.Nodes;

namespace Runtime;

public static class Compatibility
{
    public static void Verify(string baseline, string generated)
    {
        var released = JsonNode.Parse(File.ReadAllText(baseline))!.AsObject();
        // The build directory may contain files from a previous build. Only indexed versions are active.
        var index = JsonNode.Parse(File.ReadAllText(Path.Combine(generated, "index.json")))!.AsArray();
        var current = index.SelectMany(mod => mod!["provides"]!.AsArray()).Select(entry =>
        {
            var key = entry!.GetValue<string>().Split('@');
            return JsonNode.Parse(File.ReadAllText(Path.Combine(generated, "contracts", key[0], "v" + key[1] + ".json")))!;
        }).ToDictionary(node => node["key"]!.GetValue<string>());
        foreach (var (id, contract) in released)
        {
            if (!current.TryGetValue(id, out var actual))
                throw new InvalidOperationException($"CONTRACT001: missing released operation {id}");
            foreach (var (name, expected) in contract!.AsObject())
                if (!JsonNode.DeepEquals(expected, actual[name]))
                    throw new InvalidOperationException($"CONTRACT002: frozen {id} changed ({name}). Publish a new version.");
        }
    }
}

using System.Text.Json;
using Runtime;

namespace Modules.Hosting;

internal static class ReleaseFiles
{
    internal static Dictionary<string, string> Read(string? path)
    {
        if (path == null) throw new InvalidOperationException("Missing release manifest");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Invalid release manifest");
    }

    internal static void Export(Composition composition, string output, string? baseline)
    {
        composition.Export(output);
        if (baseline == null) return;
        try { Compatibility.Verify(baseline, output); }
        catch (InvalidOperationException ex)
        {
            Console.Error.WriteLine(ex.Message);
            Environment.ExitCode = 1;
        }
    }
}

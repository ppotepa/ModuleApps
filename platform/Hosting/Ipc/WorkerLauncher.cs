using System.Diagnostics;
using System.Text.Json;
using Runtime;

namespace Modules.Hosting.Ipc;

internal sealed class WorkerLauncher(PeerNetwork network, Composition app,
    IReadOnlyList<ModuleCollection.Registration> entries, Dictionary<string, int> errors, string[] extensions, string workerDirectory)
{
    private static readonly string[] SystemVariables =
    [
        "SystemRoot", "WINDIR", "TEMP", "TMP", "TMPDIR", "HOME", "USERPROFILE", "LOCALAPPDATA",
        "DOTNET_ROOT", "DOTNET_ROOT_X64", "LANG", "LC_ALL", "TZ", "SSL_CERT_FILE", "SSL_CERT_DIR", "OTEL_EXPORTER_OTLP_ENDPOINT", "OTEL_EXPORTER_OTLP_PROTOCOL", "OTEL_SERVICE_NAME", "OTEL_METRIC_EXPORT_INTERVAL", "OTEL_BSP_SCHEDULE_DELAY"
    ];

    private WorkerPlan Describe(WorkerGroup group)
    {
        var contracts = group.Members.SelectMany(u => u.Routes).Select(r => r.Message).ToHashSet();
        var modules = app.Units.Select((unit, index) =>
        {
            var local = unit.Nodes.Contains(group.Node);
            var registration = entries[index];
            var type = registration.Module.GetType();
            var routes = unit.Routes.Where(r => contracts.Contains(r.Message))
                .Select(r => new WorkerRoute(r.Kind, r.Message.AssemblyQualifiedName!,
                    r.Message.Assembly.ManifestModule.ModuleVersionId)).Distinct().ToArray();
            return new WorkerModule(unit.Info.Id, unit.Info.Version, unit.Required,
                local ? type.AssemblyQualifiedName : null, local ? type.Assembly.ManifestModule.ModuleVersionId : null,
                local ? registration.Arguments : [], routes);
        }).ToArray();
        return new(group.Node, Environment.ProcessId, network.Launch, network.Release, app.MaxDepth, app.Limits,
            network.Deployment, network.Workers.Select(w => w.Name).Distinct().ToArray(), modules,
            ManifestWriter.ContractAssemblies(group.Members).Select(a => a.ManifestModule.ModuleVersionId).ToArray(), errors, extensions);
    }

    internal static void FilterEnvironment(ProcessStartInfo start, IEnumerable<string> allowed)
    {
        start.Environment.Clear();
        foreach (var name in SystemVariables.Concat(allowed))
            if (Environment.GetEnvironmentVariable(name) is string value) start.Environment[name] = value;
    }

    internal async Task<Process> StartAsync(WorkerGroup group, CancellationToken ct)
    {
        var plan = Describe(group);
        var executable = OperatingSystem.IsWindows() ? "ModuleHost.exe" : "ModuleHost";
        var appHost = Path.Combine(workerDirectory, executable);
        var portable = !File.Exists(appHost);
        var start = new ProcessStartInfo(portable ? "dotnet" : appHost)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true
        };
        if (portable) start.ArgumentList.Add(Path.Combine(workerDirectory, "ModuleHost.dll"));
        FilterEnvironment(start, entries.Where((_, i) => app.Units[i].Nodes.Contains(group.Node)).SelectMany(r => r.Environment));
        var child = Process.Start(start) ?? throw new InvalidOperationException("Worker launch failed");
        try
        {
            await JsonSerializer.SerializeAsync(child.StandardInput.BaseStream, plan, cancellationToken: ct);
            child.StandardInput.Close();
            return child;
        }
        catch
        {
            if (!child.HasExited) child.Kill();
            child.Dispose();
            throw;
        }
    }
}

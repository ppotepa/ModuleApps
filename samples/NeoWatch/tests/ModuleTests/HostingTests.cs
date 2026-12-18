using System.Diagnostics;
using Modules.Hosting.Ipc;
using Modules.Hosting;
using Modules;

internal static class HostingTests
{
    private sealed class Instance(string id) : IAppModule
    {
        public void Register(IModuleBuilder builder) => builder.WithIdentity(id, "1");
    }

    internal static void Run()
    {
        var manifest = Path.GetTempFileName();
        try
        {
            File.WriteAllText(manifest, """{"stateful":"1"}""");
            var builder = ModuleApp.CreateBuilder([]).UseManifest(manifest).Isolate("stateful");
            builder.Modules.Add(new Instance("stateful"));
            builder.Build();
            throw new InvalidOperationException("Isolated instance lost its configuration");
        }
        catch (InvalidOperationException e) when (e.Message.Contains("Cannot isolate instance stateful"))
        {
            Console.WriteLine("PASS stateful instances rejected before worker launch");
        }
        finally { File.Delete(manifest); }

        var policy = new RestartPolicy(2, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(1));
        var window = new RestartWindow(policy);
        if (window.NextDelay() != TimeSpan.FromSeconds(1) ||
            window.NextDelay() != TimeSpan.FromSeconds(2) ||
            window.NextDelay() < TimeSpan.FromSeconds(59))
            throw new InvalidOperationException("Crash loop is not rate limited");

        string sentinel = "TEST_MODULE_SECRET_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(sentinel, "test");
        try
        {
            var start = new ProcessStartInfo();
            WorkerLauncher.FilterEnvironment(start, []);
            if (start.Environment.ContainsKey(sentinel)) throw new InvalidOperationException("Ambient secret leak");
            WorkerLauncher.FilterEnvironment(start, [sentinel]);
            if (start.Environment[sentinel] != "test") throw new InvalidOperationException("Explicit secret missing");
        }
        finally { Environment.SetEnvironmentVariable(sentinel, null); }
        Console.WriteLine("PASS restart window and worker environment allowlist");
    }
}

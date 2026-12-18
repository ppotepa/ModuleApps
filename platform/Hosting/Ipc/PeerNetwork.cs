using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Runtime;

namespace Modules.Hosting.Ipc;

// All processes derive the same address book from one release and a fresh launch ID.
internal sealed class PeerNetwork : IDisposable
{
    internal readonly Deployment Deployment;
    internal readonly InstanceDirectory DirectoryView;
    internal readonly long MaximumFrameBytes;
    internal readonly string Launch;
    internal readonly int Node;
    internal readonly WorkerGroup[] Workers;
    internal readonly string Release;
    private readonly string directory;
    private readonly Lazy<HttpClient>[] clients;
    internal HttpClient this[int node] => clients[node].Value;
    internal string Address(int node) => OperatingSystem.IsWindows()
        ? $"ma-{Launch}-{node}" : Path.Combine(directory, $"{node}.sock");

    internal PeerNetwork(Composition app, HashSet<string> isolated, WorkerPlan? worker, Deployment deployment)
    {
        // Reserve space for the JSON envelope, call path and Base64 payload.
        MaximumFrameBytes = Math.Min(int.MaxValue, Math.Max(1024 * 1024, app.Limits.MaximumBytes * 4L / 3 + 65536));
        Deployment = deployment;
        app.Node = worker?.Node ?? 0;
        Workers = ExecutionPlanner.Assign(app, isolated, deployment);
        DirectoryView = new InstanceDirectory(Workers);
        Launch = worker?.Launch ?? Guid.NewGuid().ToString("N");
        Node = worker?.Node ?? 0;
        if (worker != null && (Node < 1 || Node > Workers.Length)) throw new InvalidOperationException("Invalid worker node");
        app.Node = Node;
        foreach (var unit in app.Units.Where(u => u.Node != Node))
            unit.Address = new Modules.ModuleAddress(unit.Info.Id, "local-ipc", unit.Node.ToString());
        Release = worker?.Release ?? ExecutionPlanner.Fingerprint(app);
        directory = Path.Combine(Path.GetTempPath(), "ma-" + Launch);
        if (!OperatingSystem.IsWindows() && Node == 0)
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var factory = new PeerClientFactory(Address, MaximumFrameBytes, Release, Node);
        clients = Enumerable.Range(0, Workers.Length + 1).Select(i => new Lazy<HttpClient>(() => factory.Create(i))).ToArray();
    }

    internal void Listen(IWebHostBuilder host)
    {
        if (OperatingSystem.IsWindows()) host.UseNamedPipes(o => o.CurrentUserOnly = true);
        host.ConfigureKestrel(server =>
        {
            // A worker must never inherit public Kestrel endpoints from the product.
            server.Configure(new ConfigurationBuilder().Build(), reloadOnChange: false);
            server.Limits.MaxRequestBodySize = MaximumFrameBytes;
            if (OperatingSystem.IsWindows())
                server.ListenNamedPipe(Address(Node), x => x.Protocols = HttpProtocols.Http2);
            else
            {
                File.Delete(Address(Node));
                server.ListenUnixSocket(Address(Node), x => x.Protocols = HttpProtocols.Http2);
            }
        });
    }

    public void Dispose()
    {
        foreach (var client in clients) if (client.IsValueCreated) client.Value.Dispose();
        if (Node != 0 || OperatingSystem.IsWindows()) return;
        for (var i = 0; i < clients.Length; i++) File.Delete(Address(i));
        Directory.Delete(directory);
    }
}

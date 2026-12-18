using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Runtime;

namespace Modules.Hosting.Ipc;

internal sealed class InstanceDirectory(WorkerGroup[] workers)
{
    private int[] online = [];
    private readonly Slot[] slots = Enumerable.Range(0, workers.Length+1).Select(_ => new Slot()).ToArray();
    private readonly int[] cursors = new int[workers.Length+1];
    internal void Update(int[] nodes) => Volatile.Write(ref online, nodes);
    internal int[] Snapshot => Volatile.Read(ref online);

    internal int[] Candidates(Unit unit, string? partition, bool broadcast)
    {
        if (unit.Nodes.Length == 1) return unit.Nodes;
        var policy = workers[unit.Nodes[0]-1].Policy;
        var ready = Snapshot;
        var nodes = unit.Nodes.Where(n => ready.Contains(n)).ToArray();
        if (nodes.Length == 0) throw new ModuleError("unavailable");
        if (broadcast) return nodes;
        if (policy.Routing == "partition" && partition != null)
        {
            if (string.IsNullOrWhiteSpace(partition)) throw new ModuleError("missing_partition");
            // Rendezvous hashing on healthy slots. This is affinity for stateless work.
            return nodes.OrderByDescending(n => Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes($"{partition}/{n}"))), StringComparer.Ordinal).ToArray();
        }
        var offset = (int)((uint)Interlocked.Increment(ref cursors[unit.Nodes[0]]) % nodes.Length);
        var rotated = nodes.Skip(offset).Concat(nodes.Take(offset));
        return (policy.Routing == "least-loaded" ? rotated.OrderBy(n => slots[n].Outstanding) : rotated).ToArray();
    }

    internal Slot this[int node] => slots[node];
    internal sealed class Slot
    {
        private int outstanding;
        private int failures;
        private long until;
        private bool probe;
        internal int Outstanding => Volatile.Read(ref outstanding);
        internal bool Open { get { lock (this) return until != 0; } }
        internal bool Begin()
        {
            lock (this)
            {
                if (until != 0)
                {
                    if (Stopwatch.GetTimestamp() < until || outstanding != 0 || probe) return false;
                    probe = true;
                }
                outstanding++;
                return true;
            }
        }

        internal void End(bool failure, Placement policy)
        {
            lock (this)
            {
                outstanding--;
                if (failure && (++failures >= policy.FailureThreshold || probe))
                    until = Stopwatch.GetTimestamp() + (long)policy.BreakSeconds * Stopwatch.Frequency;
                if (!failure && (until == 0 || probe)) { failures = 0; until = 0; }
                probe = false;
            }
        }
    }
}

internal sealed class RoutedTransport : IModuleTransport
{
    private readonly PeerNetwork network;
    private readonly PeerTransport wire;
    private readonly Dictionary<(string,string), (Unit Unit,bool Query,bool Broadcast)> routes = new();
    public string Scheme => "local-ipc";

    internal RoutedTransport(PeerNetwork network, Composition app)
    {
        this.network = network;
        wire = new PeerTransport(node => network[node], network.Workers.Length, network.MaximumFrameBytes);
        foreach (var unit in app.Units)
        foreach (var route in unit.Routes.Where(r => r.Kind is "handles" or "subscribes"))
            routes[(unit.Info.Id, Unit.Op(route.Message).Key)] = (unit,
                route.Message.GetInterfaces().Any(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IQuery<>)),
                typeof(IBroadcastEvent).IsAssignableFrom(route.Message));
    }

    public async ValueTask<TransportReply> SendAsync(ModuleAddress address, TransportEnvelope message, CancellationToken ct)
    {
        if (!routes.TryGetValue((address.ModuleId, message.Operation), out var route)) throw new ModuleError("invalid_route");
        var policy = network.Deployment.Modules.GetValueOrDefault(address.ModuleId) ?? new Placement();
        var directory = network.DirectoryView;
        var nodes = directory.Candidates(route.Unit, message.PartitionKey, route.Broadcast);
        async Task<TransportReply> Send(int node)
        {
            var slot = directory[node];
            if (!slot.Begin()) throw new ModuleError("circuit_open");
            var failed = false;
            try
            {
                var reply = await wire.SendAsync(address with { Endpoint = node.ToString() }, message, ct);
                failed = reply.ErrorCode is "unavailable" or "timeout" or "internal_error";
                return reply;
            }
            catch (ModuleError error) when (error.Message == "unavailable") { failed = true; throw; }
            catch (OperationCanceledException) { failed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= message.DeadlineUnixMilliseconds; throw; }
            finally { slot.End(failed, policy); }
        }
        if (route.Broadcast)
        {
            var replies = await Task.WhenAll(nodes.Select(Send));
            return replies.FirstOrDefault(r => r.ErrorCode != null) ?? new();
        }
        var retries = route.Query ? policy.QueryRetries : 0;
        var last = "unavailable";
        foreach (var node in nodes)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var result = await Send(node);
                if (result.ErrorCode is not ("unavailable" or "busy")) return result;
                last = result.ErrorCode;
            }
            catch (ModuleError e) when (e.Message == "circuit_open") { last = e.Message; continue; }
            catch (ModuleError e) when (e.Message == "unavailable") { last = e.Message; }
            if (retries-- == 0) break;
            Telemetry.Retries.Add(1);
        }
        throw new ModuleError(last);
    }
}

using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Modules;

namespace Runtime.Ipc;

// One outstanding operation per worker. On cancellation a new session prevents late replies.
public sealed class PipeBroker<Q, T>(bool demo) : BackgroundService, IHandler<Q, T>, IReadinessCheck where Q : class, IRequest<T>
{
    private static readonly string Operation = Unit.Op(typeof(Q)).Key;
    private static readonly string Handshake = Operation + "/" + typeof(Q).Assembly.ManifestModule.ModuleVersionId;
    private readonly SemaphoreSlim mutex = new(1);
    private volatile NamedPipeServerStream? active;
    public bool Connected => active?.IsConnected == true;
    public Task<CheckResult> CheckAsync(CancellationToken ct) =>
        Task.FromResult(new CheckResult(Connected, Connected ? "ok" : "ipc_disconnected"));

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var name = "neo-" + Guid.NewGuid().ToString("N");
            using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
            if (Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                info.ArgumentList.Add(Assembly.GetEntryAssembly()!.Location);
            info.ArgumentList.Add("--WorkerPipe=" + name);
            info.ArgumentList.Add("--Demo=" + demo);
            using var child = Process.Start(info) ?? throw new InvalidOperationException("Worker launch failed");
            try
            {
                using var start = CancellationTokenSource.CreateLinkedTokenSource(ct);
                start.CancelAfter(TimeSpan.FromSeconds(10));
                await pipe.WaitForConnectionAsync(start.Token);
                if ((await pipe.ReceiveAsync(start.Token)).Operation != Handshake) throw new InvalidDataException("Worker mismatch");
                active = pipe;
                await child.WaitForExitAsync(ct);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                Console.Error.WriteLine("Gateway IPC: " + e.GetType().Name);
            }
            finally
            {
                active = null;
                pipe.Dispose();
                if (!child.HasExited) child.Kill();
            }
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
    }

    public async Task<T> HandleAsync(Q request, CancellationToken ct)
    {
        await mutex.WaitAsync(ct);
        try
        {
            var pipe = active ?? throw new ModuleError("unavailable");
            var id = Guid.NewGuid();
            try
            {
                await pipe.WriteAsync(new Frame(id, Operation, JsonSerializer.SerializeToElement(request)), ct);
                var reply = await pipe.ReceiveAsync(ct);
                if (reply.Id != id || reply.Operation != Operation) throw new InvalidDataException("Mismatched response");
                if (reply.Error != null) throw new ModuleError(reply.Error);
                return reply.Payload!.Value.Deserialize<T>()!;
            }
            catch (Exception e) when (e is not ModuleError)
            {
                if (ReferenceEquals(active, pipe)) active = null;
                pipe.Dispose();
                ct.ThrowIfCancellationRequested();
                throw new ModuleError("unavailable");
            }
        }
        finally { mutex.Release(); }
    }

    public static async Task ServeAsync(string name, IApplicationModule module)
    {
        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(10000);
        using var host = new Composition(module) { Ready = () => true };
        var info = host.Units.Single().Info;
        host.Build(new() { { info.Id, info.Version } });
        var client = new Client<Q, T>(host);
        try
        {
            await pipe.WriteAsync(new Frame(Guid.Empty, Handshake), CancellationToken.None);
            while (true)
            {
                var message = await pipe.ReceiveAsync(CancellationToken.None);
                if (message.Operation != Operation) throw new InvalidDataException("Unknown operation");
                Frame reply;
                try
                {
                    var value = await client.SendAsync(message.Payload!.Value.Deserialize<Q>()!, CancellationToken.None);
                    reply = new Frame(message.Id, Operation, JsonSerializer.SerializeToElement(value));
                }
                catch (Exception e)
                {
                    reply = new Frame(message.Id, Operation, Error: e is ModuleError ? e.Message :
                        e is OperationCanceledException ? "timeout" : "internal_error");
                }
                await pipe.WriteAsync(reply, CancellationToken.None);
            }
        }
        catch (IOException) { /* Parent closed the session. */ }
    }
}

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using Runtime;
using Modules.Hosting.Ipc;
using System.Text.Json;

namespace Modules.Hosting;

public sealed class ModuleApp : IAsyncDisposable
{
    private readonly Composition composition;
    private readonly WebApplication? web;

    private readonly IDisposable? network;
    internal ModuleApp(Composition composition, WebApplication? web, IDisposable? network = null)
        => (this.composition, this.web, this.network) = (composition, web, network);

    public static ModuleAppBuilder CreateBuilder(string[] args) => new(args);

    public static async Task RunWorkerAsync(Stream bootstrap, CancellationToken ct = default)
    {
        var plan = await JsonSerializer.DeserializeAsync<WorkerPlan>(bootstrap, cancellationToken: ct)
            ?? throw new InvalidDataException("Missing worker plan");
        await using var worker = new ModuleAppBuilder([], plan).Build();
        await worker.RunAsync(ct);
    }

    public async Task RunAsync(CancellationToken ct = default)
    {
        if (web is null) return;
        await web.StartAsync(ct);
        await web.WaitForShutdownAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        try { if (web is not null) await web.DisposeAsync(); }
        finally { composition.Dispose(); network?.Dispose(); }
    }
}

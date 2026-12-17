using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using Runtime;

namespace Modules.Hosting;

public sealed class ModuleApp : IAsyncDisposable
{
    private readonly Composition composition;
    private readonly WebApplication? web;

    internal ModuleApp(Composition composition, WebApplication? web)
        => (this.composition, this.web) = (composition, web);

    public static ModuleAppBuilder CreateBuilder(string[] args) => new(args);

    public async Task RunAsync(CancellationToken ct = default)
    {
        if (web is null) return;
        await web.StartAsync(ct);
        await web.WaitForShutdownAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        try { if (web is not null) await web.DisposeAsync(); }
        finally { composition.Dispose(); }
    }
}

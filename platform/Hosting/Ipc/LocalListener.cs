using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Runtime;

namespace Modules.Hosting.Ipc;

// The root's public HTTP listener never exposes the internal dispatch endpoints.
internal sealed class LocalListener(PeerNetwork network, PeerIngress ingress, Health health)
    : IHostedService, IAsyncDisposable
{
    private WebApplication? listener;

    public async Task StartAsync(CancellationToken ct)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        network.Listen(builder.WebHost);
        listener = builder.Build();
        ingress.Map(listener, health, null);
        await listener.StartAsync(ct);
    }

    public Task StopAsync(CancellationToken ct) => listener?.StopAsync(ct) ?? Task.CompletedTask;
    public ValueTask DisposeAsync() => listener?.DisposeAsync() ?? ValueTask.CompletedTask;
}

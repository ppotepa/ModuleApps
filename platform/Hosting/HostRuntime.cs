using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Modules.Hosting.Ipc;
using Runtime;

namespace Modules.Hosting;

internal sealed class HostRuntime(WebApplicationBuilder web, WorkerPlan? worker, Func<bool>[] gates,
    IReadOnlyList<ModuleCollection.Registration> entries, Dictionary<string, int> errorCodes, Func<string, int> status, string[] extensions)
{
    internal ModuleApp Build(Composition composition, PeerNetwork? network)
    {
        Supervisor? supervisor = null;
        WorkerLease? lease = null;
        var health = new Health(composition, () => gates.All(check => check()) && (supervisor?.Ready ?? true));
        composition.Ready = () => health.Ready && (lease?.Valid ?? true);
        PeerIngress? ingress = null;
        Unit? remoteHttp = null;
        if (network != null)
        {
            ingress = new PeerIngress(composition, network);
            composition.Transports.Add(new RoutedTransport(network, composition));
            if (network.Node == 0)
            {
                var httpModules = composition.Units.Where(u => u.Node != 0 && u.Registers<IModuleEndpoints>()).ToArray();
                if (httpModules.Length > 1)
                    throw new InvalidOperationException("Only one isolated HTTP module can own the fallback route");
                remoteHttp = httpModules.SingleOrDefault();
                supervisor = new Supervisor(network, health,
                    new WorkerLauncher(network, composition, entries, errorCodes, extensions,
                        Path.GetFullPath(web.Configuration["WorkerDirectory"] ?? AppContext.BaseDirectory)), RestartPolicy.From(web.Configuration));
                health.RemoteStatus = supervisor.Status;
                web.Services.AddHostedService(_ => new LocalListener(network, ingress, health));
                web.Services.AddHostedService(_ => supervisor);
            }
            else
            {
                network.Listen(web.WebHost);
                web.Logging.SetMinimumLevel(LogLevel.Error);
                web.Services.AddHostedService(_ => lease!);
            }
        }
        web.Services.AddHostedService(_ => health);
        foreach (var service in composition.Extensions<IHostedService>())
            web.Services.AddSingleton<IHostedService>(service);
        var app = web.Build();
        try
        {
            if (network is { Node: > 0 })
            {
                lease = new WorkerLease(app.Lifetime, worker!.Parent);
                ingress!.Map(app, health, lease);
            }
            if (worker == null)
            {
                Operations.Map(app, supervisor, health);
                app.Services.GetService<RemoteExecution>()?.Map(app, composition);
            }
            HttpPipeline.Map(app, composition, health, status);
            if (remoteHttp != null) HttpBridge.Map(app, network!, remoteHttp);
            return new ModuleApp(composition, app, network);
        }
        catch
        {
            ((IDisposable)app).Dispose();
            throw;
        }
    }
}

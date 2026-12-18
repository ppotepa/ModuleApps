using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Runtime;
using Modules.Hosting.Ipc;

namespace Modules.Hosting;

public sealed class ModuleAppBuilder
{
    private readonly WebApplicationBuilder web;
    private readonly List<Func<bool>> availability = [];
    private Func<string, int> errorStatus = code => code switch
    {
        "missing_partition" or "missing_idempotency_key" => 400,
        "idempotency_conflict" or "idempotency_pending" => 409,
        "busy" => 429, "unavailable" or "circuit_open" => 503, "timeout" => 504, "message_too_large" => 413, _ => 500
    };
    private Dictionary<string, int> errorCodes = [];
    private readonly WorkerPlan? worker;
    private string? manifest;
    private bool built;
    private readonly List<string> extensions = [];

    public ModuleAppBuilder UseExtension<T>() where T : IHostExtension, new()
    {
        if (built) throw new InvalidOperationException("The host has already been built");
        extensions.Add(typeof(T).AssemblyQualifiedName!);
        return this;
    }

    private readonly HashSet<string> isolated = new(StringComparer.Ordinal);

    internal ModuleAppBuilder(string[] args, WorkerPlan? worker = null)
    {
        this.worker = worker;
        web = worker == null ? WebApplication.CreateBuilder(args)
            : WebApplication.CreateEmptyBuilder(new WebApplicationOptions
            {
                Args = [], ContentRootPath = AppContext.BaseDirectory
            });
        if (worker != null)
        {
            web.WebHost.UseKestrel();
            web.Services.AddRouting();
            foreach (var item in worker.Modules)
            {
                Modules.Add(item.Create());
                if (!item.Required) Modules.Optional();
            }
            UseErrorStatus(worker.ErrorCodes);
            isolated.UnionWith(worker.Groups);
        }
    }

    public ModuleAppBuilder Isolate(string moduleId)
    {
        isolated.Add(moduleId);
        return this;
    }

    public IConfiguration Configuration => web.Configuration;
    public TransportOptions Transports { get; } = new();
    public MessagingOptions Messaging { get; } = new();
    public ModuleCollection Modules { get; } = new();

    public ModuleAppBuilder UseManifest(string path)
    {
        manifest = Path.GetFullPath(path, AppContext.BaseDirectory);
        return this;
    }

    public ModuleAppBuilder UseErrorStatus(Func<string, int> map)
    {
        errorStatus = map;
        return this;
    }

    public ModuleAppBuilder UseErrorStatus(IReadOnlyDictionary<string, int> mapping)
    {
        errorCodes = new(mapping);
        return this;
    }

    private int Status(string code) => errorCodes.TryGetValue(code, out var result) ? result : errorStatus(code);

    public ModuleAppBuilder RequireAvailability(Func<bool> check)
    {
        availability.Add(check);
        return this;
    }

    public ModuleApp Build()
    {
        if (built) throw new InvalidOperationException("The host has already been built");
        built = true;
        var expected = worker?.Modules.ToDictionary(m => m.Id, m => m.Version)
            ?? ReleaseFiles.Read(manifest);
        var deployment = worker?.Deployment ?? Deployment.Load(Configuration["Export"] == null ? Configuration["Deployment"] : null);
        var composition = Modules.Compose(deployment, expected, isolated, worker != null);
        composition.MaxDepth = worker?.MaxDepth ?? Configuration.GetValue("MaxCallDepth", Messaging.MaxDepth);
        composition.ConfigureMessaging(worker?.Limits ?? Messaging.Read(Configuration));
        if (composition.MaxDepth is < 1 or > 128) throw new InvalidOperationException("MaxCallDepth must be 1..128");
        PeerNetwork? network = null;
        try
        {
            if (worker != null || Configuration["Export"] == null)
            {
                if (worker == null && Configuration["Isolate"] is string selection)
                {
                    if (selection == "*") isolated.UnionWith(expected.Keys);
                    else isolated.UnionWith(selection.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                }
                if (worker == null) deployment.Validate(composition, isolated);
                if (isolated.Count > 0) network = new PeerNetwork(composition, isolated, worker, deployment);
            }
            if (worker == null)
            {
                for (var i = 0; i < composition.Units.Length; i++)
                {
                    var unit = composition.Units[i];
                    if (unit.Node != 0 && !Modules.Entries[i].CanIsolate)
                        throw new InvalidOperationException($"Cannot isolate instance {unit.Info.Id}. Use Add<T>() or AddConfigured<T>().");
                }
            }
            worker?.Validate(composition);
            if (worker != null)
                foreach (var unit in composition.Local)
                    if (worker.Deployment.Modules.TryGetValue(unit.Info.Id, out var policy))
                        unit.Work.Configure(policy.MaxConcurrency, policy.QueueCapacity, policy.Operations);
            Transports.Apply(composition);
            if (worker == null) RemoteExecution.Configure(composition, deployment, web.Services);
            composition.Build(expected);
            if (worker == null && Configuration["Export"] is string output)
            {
                ReleaseFiles.Export(composition, output, Configuration["VerifyContracts"]);
                return new ModuleApp(composition, null);
            }

            var plugins = worker?.Extensions ?? extensions.Distinct().ToArray();
            foreach (var name in plugins)
            {
                var type = Type.GetType(name, throwOnError: true)!;
                ((IHostExtension)Activator.CreateInstance(type)!).Configure(web.Services, composition.Node);
            }
            return new HostRuntime(web, worker, availability.ToArray(), Modules.Entries, errorCodes, Status, plugins)
                .Build(composition, network);
        }
        catch
        {
            network?.Dispose();
            composition.Dispose();
            throw;
        }
    }

}

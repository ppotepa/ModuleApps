using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Runtime;

namespace Modules.Hosting;

public sealed class ModuleCollection
{
    internal ModuleCollection() { }
    private readonly List<IAppModule> modules = [];
    internal IAppModule[] Snapshot() => modules.ToArray();

    public ModuleCollection Add<T>() where T : IAppModule, new() => Add(new T());

    public ModuleCollection Add(IAppModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        modules.Add(module);
        return this;
    }
}

public sealed class ModuleAppBuilder
{
    private readonly WebApplicationBuilder web;
    private readonly List<Func<bool>> availability = [];
    private Func<string, int> errorStatus = _ => 500;
    private string? manifest;
    private bool built;

    internal ModuleAppBuilder(string[] args) => web = WebApplication.CreateBuilder(args);
    public IConfiguration Configuration => web.Configuration;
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

    public ModuleAppBuilder RequireAvailability(Func<bool> check)
    {
        availability.Add(check);
        return this;
    }

    public ModuleApp Build()
    {
        if (built) throw new InvalidOperationException("The host has already been built");
        built = true;
        var path = manifest ?? throw new InvalidOperationException("Missing release manifest");
        var expected = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Invalid release manifest");
        var composition = new Composition(Modules.Snapshot());
        try
        {
            composition.Build(expected);
            if (Configuration["Export"] is string output)
            {
                composition.Export(output);
                if (Configuration["VerifyContracts"] is string baseline)
                {
                    try { Compatibility.Verify(baseline, output); }
                    catch (InvalidOperationException ex)
                    {
                        Console.Error.WriteLine(ex.Message);
                        Environment.ExitCode = 1;
                    }
                }
                return new ModuleApp(composition, null);
            }

            var gates = availability.ToArray();
            var health = new Health(composition, () => gates.All(check => check()));
            composition.Ready = () => health.Ready;
            web.Services.AddHostedService(_ => health);
            foreach (var worker in composition.Extensions<IHostedService>())
                web.Services.AddSingleton<IHostedService>(worker);
            var app = web.Build();
            try
            {
                HttpPipeline.Map(app, composition, health, errorStatus);
                return new ModuleApp(composition, app);
            }
            catch
            {
                ((IDisposable)app).Dispose();
                throw;
            }
        }
        catch
        {
            composition.Dispose();
            throw;
        }
    }
}

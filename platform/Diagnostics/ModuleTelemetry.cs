using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Modules.Hosting;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Modules.Diagnostics;

/// <summary>Opt-in OTLP export for the product host and its supervised workers.</summary>
public sealed class ModuleTelemetry : IHostExtension
{
    public void Configure(IServiceCollection services, int node)
    {
        var name = Environment.GetEnvironmentVariable("OTEL_SERVICE_NAME") ?? "ModuleApps";
        var id = $"{Environment.MachineName}-{node}-{Environment.ProcessId}";
        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(name, serviceInstanceId: id))
            .WithTracing(tracing => tracing.AddSource("AppModules", "Microsoft.AspNetCore").AddOtlpExporter())
            .WithMetrics(metrics => metrics.AddMeter("AppModules", "System.Runtime").AddOtlpExporter());
        services.AddLogging(logging => logging.AddOpenTelemetry(options =>
        {
            options.SetResourceBuilder(ResourceBuilder.CreateDefault().AddService(name, serviceInstanceId: id));
            options.AddOtlpExporter();
        }));
    }
}

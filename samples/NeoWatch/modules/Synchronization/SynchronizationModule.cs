using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Modules;
using Neo;

namespace Synchronization;

public sealed class SynchronizationModule(bool enabled = true) : IAppModule
{
    public void Register(IModuleBuilder builder)
    {
        builder.WithIdentity("neo.synchronization", "1.0.0");

        builder.Messages.Require<EnsureCoverage>();

        if (enabled) builder.Services.AddHostedService<Prefetch>();
    }
}

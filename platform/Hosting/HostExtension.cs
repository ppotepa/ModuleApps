using Microsoft.Extensions.DependencyInjection;

namespace Modules.Hosting;

/// <summary>Trusted extensions deployed alongside the host and every worker.</summary>
public interface IHostExtension
{
    void Configure(IServiceCollection services, int node);
}

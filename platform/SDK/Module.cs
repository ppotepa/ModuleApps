using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Modules;

public abstract class AppModule : IApplicationModule
{
    public virtual void Configure(IServiceCollection services) { }
}

public interface IModuleEndpoints
{
    void Map(IEndpointRouteBuilder routes, IAvailability application);
}

public interface IAvailability { bool Ready { get; } }

public delegate Task<T> Next<T>(CancellationToken ct);
public interface IPipelineBehavior<Q, T> where Q : IRequest<T>
{
    Task<T> InvokeAsync(Q request, Next<T> next, CancellationToken ct);
}

public interface IValidator<in Q>
{
    void Validate(Q request);
}

public abstract class QueryHandler<Q, T> : IHandler<Q, T> where Q : IQuery<T>
{
    public Task<T> HandleAsync(Q request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return ExecuteAsync(request, ct);
    }
    protected abstract Task<T> ExecuteAsync(Q request, CancellationToken ct);
}

using Microsoft.AspNetCore.Routing;

namespace Modules;

public interface IModuleEndpoints
{
    void Map(IEndpointRouteBuilder routes, IAvailability application);
}

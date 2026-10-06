using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Contracts;

public interface IRoutingService
{
    Route ComputeFastestRoute(Position from, Position to);
    Route ComputeGroupedRoute(Position start, List<DeliveryJob> jobs);
}

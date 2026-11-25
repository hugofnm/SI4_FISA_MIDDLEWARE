using Polyveroo.SharedLibrary.Models;
using Route = Polyveroo.SharedLibrary.Models.Route;

namespace Polyveroo.QuoteService;

public interface IQuoteDependencies
{
    Route ComputeRoute(Position from, Position to);
    List<Driver> GetAvailableDrivers(Position pickup);
    DeliveryJob CreateJob(Quote quote);
    DeliveryJob GetJob(Guid jobId);
}

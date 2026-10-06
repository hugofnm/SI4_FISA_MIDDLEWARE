using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Contracts;

public interface ITrackingService
{
    void UpdatePosition(Guid followId, Position position);
    void CompleteDelivery(Guid followId);
}

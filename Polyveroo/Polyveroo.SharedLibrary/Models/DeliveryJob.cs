using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Models;

public class DeliveryJob
{
    private Guid id;
    private Guid quoteId;

    private decimal price;
    private JobStatus status;

    private Guid driverId;
    private Guid followId;
    
    
}
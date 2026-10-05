using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Models;

public class DeliveryRequest
{
    private Guid id;
    private Position pickUpPosition;
    private Position dropOffPosition;

    private int itemCount;
    private Urgency urgency;
    
    public DeliveryRequest(Position pickUpPosition, Position dropOffPosition, int itemCount, Urgency urgency) 
    {
        id = Guid.NewGuid();
        this.pickUpPosition = pickUpPosition;
        this.dropOffPosition = dropOffPosition;
        this.itemCount = itemCount;
        this.urgency = urgency;
    }
}
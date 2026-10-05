namespace Polyveroo.SharedLibrary.Models;

public class Quote
{
    private Guid id;
    private DeliveryRequest deliveryRequest;
    
    private decimal price;
    private TimeSpan estimatedTime;

    public Quote(DeliveryRequest deliveryRequest)
    {
        this.id = Guid.NewGuid();
        this.deliveryRequest = deliveryRequest;
    }
}
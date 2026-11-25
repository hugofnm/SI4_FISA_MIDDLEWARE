namespace Polyveroo.SharedLibrary.Models;

public class Quote
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DeliveryRequest Request { get; set; } = new();
    public decimal Price { get; set; }
    public TimeSpan EstimatedTime { get; set; }
    public double Distance { get; set; } // en mètres, celle de l'itinéraire utilisé pour le prix
    public DateTime ExpiresAt { get; set; } // fin de validité du devis (UTC), il ne peut plus être accepté après
}

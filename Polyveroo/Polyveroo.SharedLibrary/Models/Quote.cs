namespace Polyveroo.SharedLibrary.Models;

// Rôle : un devis : prix, durée et distance estimés pour une demande, valable jusqu'à ExpiresAt.
// Utilise : DeliveryRequest (demande chiffrée).
// Utilisée par : IQuoteService (devis renvoyé), IJobService (CreateJob) ; QuoteService (calcul et stockage),
// JobService (crée la mission depuis le devis) ; Ps7Client, Ps7Endpoints [passerelle].
public class Quote
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DeliveryRequest Request { get; set; } = new();
    public decimal Price { get; set; }
    public TimeSpan EstimatedTime { get; set; }
    public double Distance { get; set; } // en mètres, celle de l'itinéraire utilisé pour le prix
    public DateTime ExpiresAt { get; set; } // fin de validité du devis (UTC), il ne peut plus être accepté après
}

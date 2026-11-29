using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Models;

// Rôle : la demande de livraison du client (pickup, dropoff, colis, urgence, heure voulue) et sa validation.
// Utilise : Position (pickup / dropoff et leur validation), Urgency (niveau d'urgence).
// Utilisée par : Quote, DeliveryJob (demande d'origine), IQuoteService (entrée du devis) ;
// QuoteService (validation, prix, stockage), JobService (stockage avec la mission) ;
// passerelle : Ps7Endpoints, ServiceEndpoints, Ps7Client (construire et envoyer la demande).
public class DeliveryRequest
{
    public Position Pickup { get; set; } = new();
    public Position Dropoff { get; set; } = new();
    public int ItemCount { get; set; } = 1;
    public double Weight { get; set; } // en kg, 0 si le client ne le connait pas
    // identifiant côté client (ex : la commande PolyMiam), gardé avec la mission pour relier les événements
    public string? Reference { get; set; }
    public Urgency Urgency { get; set; } = Urgency.NORMAL;
    // heure de livraison promise par le client (UTC), null = au plus tôt.
    // PS7 refuse un devis qui ne peut pas la tenir, puis en fait l'heure limite de la mission
    public DateTime? DeliverAt { get; set; }

    public List<string> Validate()
    {
        var errors = new List<string>();

        if (Pickup is null)
            errors.Add("Pickup est obligatoire.");
        else
            errors.AddRange(Pickup.Validate(nameof(Pickup)));

        if (Dropoff is null)
            errors.Add("Dropoff est obligatoire.");
        else
            errors.AddRange(Dropoff.Validate(nameof(Dropoff)));

        if (Pickup is not null && Dropoff is not null && errors.Count == 0
            && Pickup.Latitude == Dropoff.Latitude && Pickup.Longitude == Dropoff.Longitude)
            errors.Add("Pickup et Dropoff doivent être différents.");

        if (ItemCount < 1)
            errors.Add("ItemCount doit être supérieur ou égal à 1.");

        if (!double.IsFinite(Weight) || Weight < 0)
            errors.Add("Weight doit être un poids positif en kg.");

        if (Reference is { Length: > 100 })
            errors.Add("Reference ne doit pas dépasser 100 caractères.");

        if (!Enum.IsDefined(Urgency))
            errors.Add("Urgency est invalide.");

        return errors;
    }
}

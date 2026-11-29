using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Models;

// Rôle : une mission de livraison créée depuis un devis accepté, avec son statut et son livreur.
// Utilise : DeliveryRequest (demande d'origine), JobStatus (cycle de vie), FailureReason (motif si FAILED).
// Utilisée par : IJobService, IQuoteService, IRoutingService (contrats), JobDetails (mission consultée) ;
// JobService (stockage et logique des missions), QuoteService (mission créée à l'acceptation),
// RoutingService / OrsClient / HaversineEstimator (arrêts d'une tournée), TrackingService (mission suivie) ;
// passerelle : Ps7Client, Ps7Endpoints, LivreurEndpoints, LivreurAuto.
public class DeliveryJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid QuoteId { get; set; }
    public DeliveryRequest Request { get; set; } = new();
    public decimal Price { get; set; }
    public double Distance { get; set; } // en mètres, reprise du devis
    // heure de livraison promise au client (UTC) : Request.DeliverAt, sinon acceptation du devis + EstimatedTime ;
    // repoussée à l'acceptation si la tournée du livreur ne permet plus de la tenir
    public DateTime Deadline { get; set; }
    // heure (UTC) à partir de laquelle la mission est proposée aux livreurs : une livraison programmée
    // n'est pas prise des heures à l'avance (voir JobOptions.OfferWindow)
    public DateTime AvailableFrom { get; set; }
    public JobStatus Status { get; set; } = JobStatus.PENDING;
    public Guid? DriverId { get; set; }
    public Guid? FollowId { get; set; }
    // rempli quand la mission passe FAILED
    public FailureReason? FailureReason { get; set; }
}

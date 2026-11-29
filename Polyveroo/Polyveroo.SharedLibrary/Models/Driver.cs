using Polyveroo.SharedLibrary.Models.Enums;

namespace Polyveroo.SharedLibrary.Models;

// Rôle : un livreur, avec son statut et sa position.
// Utilise : DriverStatus (disponibilité), Position (position actuelle).
// Utilisée par : IDriverService (contrat) ; DriverService / DriverStore / DriverDbContext (gestion et stockage),
// JobService (livreur qui accepte), QuoteService (livreurs disponibles), TrackingService (nom et position) ;
// passerelle : Ps7Client, LivreurEndpoints, LivreurAuto.
public class Driver
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public DriverStatus Status { get; set; } = DriverStatus.OFFLINE;
    public Position Position { get; set; } = new();
}

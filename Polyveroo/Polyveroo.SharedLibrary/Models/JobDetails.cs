namespace Polyveroo.SharedLibrary.Models;

// Rôle : le détail d'une mission présenté à un livreur avant de l'accepter (trajets, tournée, regroupements).
// Utilise : DeliveryJob (mission consultée), Route (trajet, approche et tournée).
// Utilisée par : IJobService (retour de GetJobDetails) ; JobService (le construit) ; Ps7Client, LivreurAuto [passerelle].
// ce que voit un livreur quand il consulte une mission (scénario 3)
public class JobDetails
{
    public DeliveryJob Job { get; set; } = new();

    // trajet le plus rapide pickup -> dropoff, à pied ou avec un vélo JCDecaux
    public Route Route { get; set; } = new();

    // trajet du livreur depuis sa position jusqu'au restaurant, à pied ou en Vélo'v si c'est plus rapide
    public Route Approach { get; set; } = new();

    // tournée complète depuis la position du livreur : ses missions en cours + celle-ci + celles regroupées
    public Route Tour { get; set; } = new();

    // autres missions en attente qu'on peut prendre dans la même tournée sans être en retard
    public List<Guid> GroupedJobIds { get; set; } = new();

    // false si la tournée fait dépasser l'heure promise d'au moins une mission : l'acceptation reste possible,
    // AcceptJob repousse alors ces heures à la fin estimée de la tournée
    public bool DeadlinesRespected { get; set; }
}

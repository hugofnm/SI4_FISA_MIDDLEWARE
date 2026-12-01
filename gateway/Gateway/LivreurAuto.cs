using System.Collections.Concurrent;
using System.ServiceModel;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Gateway;

// accepte chaque nouvelle mission, va au restaurant, roule le long du tracé puis livre.
public sealed class LivreurAuto(IOptions<GatewayOptions> options, IPs7Client ps7, ILogger<LivreurAuto> logger)
    : BackgroundService
{
    public const string Nom = "Livreur auto";
    private const int PointsTrajet = 10;
    // en attendant sa première mission il est au point de rendez-vous des livreurs (barycentre des restaurants,
    // comme dans l'espace livreur), sinon PS7 refuserait tous les devis faute de livreur
    private static readonly Position RendezVous = new(45.776215, 4.835287, "Point de rendez-vous");

    // missions en cours de traitement et livreurs déjà pris, pour ne pas les donner deux fois
    private readonly ConcurrentDictionary<Guid, bool> _missions = new();
    private readonly ConcurrentDictionary<Guid, bool> _occupes = new();
    private readonly object _choix = new();

    // boucle de fond lancée au démarrage si l'option LivreurAuto est active (Gateway__LivreurAuto=true ./gateway/launch.py start) : chaque seconde, prend les nouvelles missions PS7 et les livre
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.LivreurAuto)
            return;
        logger.LogInformation("Livreur automatique activé : les nouvelles missions sont acceptées et livrées seules");

        var enLigne = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // PS7 peut démarrer après la passerelle : on réessaie jusqu'à y arriver
                if (!enLigne)
                {
                    MettreEnLigne();
                    enLigne = true;
                }
                foreach (var job in ps7.GetPendingJobs())
                {
                    if (!_missions.TryAdd(job.Id, true))
                        continue;
                    _ = Task.Run(async () =>
                    {
                        try { await LivrerAsync(job, stoppingToken); }
                        finally { _missions.TryRemove(job.Id, out _); }
                    }, stoppingToken);
                }
            }
            catch (Exception e) when (e is CommunicationException or TimeoutException)
            {
                logger.LogWarning("Livreur automatique : PS7 injoignable ({Message})", e.Message);
            }

            try { await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    // fait toute une livraison : accepte la mission, récupère le repas, avance sur le tracé puis livre. Lancée par ExecuteAsync pour chaque nouvelle mission.
    // false si la mission n'a pas été livrée (prise par un autre livreur, annulée, PS7 en panne)
    public async Task<bool> LivrerAsync(DeliveryJob job, CancellationToken stop)
    {
        var pause = options.Value.LivreurAutoPause;
        Driver? livreur = null;
        try
        {
            // le client voit d'abord "recherche d'un livreur"
            await Task.Delay(pause, stop);
            livreur = Choisir(job.Request.Pickup);
            var details = ps7.GetJobDetails(job.Id, livreur.Id);
            var followId = ps7.AcceptJob(job.Id, livreur.Id);
            logger.LogInformation("{Livreur} accepte la mission {JobId}", livreur.Name, job.Id);

            // au restaurant : déjà sur place, il attend le repas
            await Task.Delay(pause * 1.5, stop);
            ps7.ConfirmPickup(followId);

            var chemin = details.Route.Path.Count >= 2 ? details.Route.Path : [job.Request.Pickup, job.Request.Dropoff];
            foreach (var point in Echantillonner(chemin))
            {
                await Task.Delay(pause * 2 / PointsTrajet, stop);
                ps7.UpdateTrackingPosition(followId, point);
            }

            ps7.CompleteDelivery(followId);
            logger.LogInformation("{Livreur} a livré la mission {JobId}", livreur.Name, job.Id);
            return true;
        }
        catch (FaultException e)
        {
            // prise par un vrai livreur, ou annulée par le client entre deux étapes
            logger.LogInformation("Livreur automatique : mission {JobId} abandonnée ({Message})", job.Id, e.Message);
            return false;
        }
        catch (Exception e) when (e is CommunicationException or TimeoutException)
        {
            logger.LogWarning("Livreur automatique : mission {JobId} interrompue, PS7 injoignable ({Message})", job.Id, e.Message);
            return false;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            if (livreur is not null)
                _occupes.TryRemove(livreur.Id, out _);
        }
    }

    // met un livreur auto en ligne au point de rendez-vous (réutilisé s'il l'est déjà), sinon PS7 refuserait les devis faute de livreur. Appelée au début de ExecuteAsync
    public Driver MettreEnLigne()
    {
        lock (_choix)
        {
            var autos = ps7.GetDrivers().Where(d => d.Name.StartsWith(Nom, StringComparison.Ordinal)).ToList();
            var enLigne = autos.FirstOrDefault(d => d.Status != DriverStatus.OFFLINE);
            if (enLigne is not null)
                return enLigne;

            var livreur = autos.FirstOrDefault() ?? ps7.CreateDriver(new Driver { Name = $"{Nom} 1" });
            ps7.UpdateDriverPosition(livreur.Id, RendezVous);
            ps7.SetDriverStatus(livreur.Id, DriverStatus.AVAILABLE);
            logger.LogInformation("{Livreur} en ligne au point de rendez-vous", livreur.Name);
            return ps7.GetDriver(livreur.Id);
        }
    }

    // un livreur auto libre, sinon on en crée un ; il se place au restaurant et passe disponible. Appelée par LivrerAsync
    private Driver Choisir(Position restaurant)
    {
        Driver livreur;
        lock (_choix)
        {
            var autos = ps7.GetDrivers().Where(d => d.Name.StartsWith(Nom, StringComparison.Ordinal)).ToList();
            livreur = autos.FirstOrDefault(d => d.Status != DriverStatus.DELIVERING && !_occupes.ContainsKey(d.Id))
                      ?? ps7.CreateDriver(new Driver { Name = $"{Nom} {autos.Count + 1}" });
            _occupes[livreur.Id] = true;
        }
        ps7.UpdateDriverPosition(livreur.Id, new Position(restaurant.Latitude, restaurant.Longitude, restaurant.Name));
        ps7.SetDriverStatus(livreur.Id, DriverStatus.AVAILABLE);
        return livreur;
    }

    // quelques points répartis sur le tracé, le dernier est l'arrivée. Utilisée par LivrerAsync pour faire avancer le livreur
    private static List<Position> Echantillonner(List<Position> chemin)
    {
        var points = new List<Position>();
        for (int i = 1; i <= PointsTrajet; i++)
            points.Add(chemin[(chemin.Count - 1) * i / PointsTrajet]);
        return points;
    }
}

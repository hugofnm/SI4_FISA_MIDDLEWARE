using System.Collections.Concurrent;
using System.Security.Claims;
using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Gateway;

// le compte keycloak d'un livreur -> son livreur PS7 (retrouvé par le nom, créé sinon)
public sealed class Livreurs(IPs7Client ps7)
{
    private readonly ConcurrentDictionary<string, Guid> _ids = new();
    private readonly object _creation = new();

    // nom affiché du livreur (claim name de Keycloak, sinon son identifiant). Sert à retrouver ou créer son livreur PS7 dans Moi
    public static string Nom(ClaimsPrincipal user) =>
        user.FindFirst("name")?.Value ?? user.Identity?.Name ?? throw new InvalidOperationException("Utilisateur sans nom.");

    // livreur PS7 de l'utilisateur connecté, créé à sa première visite de l'espace livreur. Appelée par les routes /api/ps7/driver
    public Driver Moi(ClaimsPrincipal user)
    {
        var username = user.Identity?.Name ?? throw new InvalidOperationException("Utilisateur sans nom.");
        if (_ids.TryGetValue(username, out var id))
        {
            try
            {
                return ps7.GetDriver(id);
            }
            catch (FaultException e) when (e.Message.Contains("introuvable", StringComparison.OrdinalIgnoreCase))
            {
                // supprimé côté PS7, on le recrée
                _ids.TryRemove(username, out _);
            }
        }

        lock (_creation)
        {
            var nom = Nom(user);
            var livreur = ps7.GetDrivers().FirstOrDefault(d => d.Name == nom)
                          ?? ps7.CreateDriver(new Driver { Name = nom });
            _ids[username] = livreur.Id;
            return livreur;
        }
    }
}

public record ChangementStatut(DriverStatus Status);

public record SignalementEchec(FailureReason Reason);

public static class LivreurEndpoints
{
    // routes de l'espace livreur (/api/ps7/driver), réservées aux rôles livreur et admin. Appelée une fois au démarrage dans Program.cs
    public static RouteGroupBuilder MapLivreur(this IEndpointRouteBuilder app)
    {
        var livreur = app.MapGroup("/api/ps7/driver");

        // ses infos (nom, statut, position) : à l'ouverture de l'espace livreur
        livreur.MapGet("/me", (HttpContext context, Livreurs livreurs) =>
            Ps7Endpoints.Appeler(() => livreurs.Moi(context.User)));

        // passe le livreur en ligne ou hors ligne : bouton de statut de l'espace livreur
        livreur.MapPut("/me/status", (ChangementStatut corps, HttpContext context, Livreurs livreurs, IPs7Client ps7) =>
            Validation.Statut(corps.Status) ?? Ps7Endpoints.Appeler(() =>
            {
                var moi = livreurs.Moi(context.User);
                ps7.SetDriverStatus(moi.Id, corps.Status);
                return ps7.GetDriver(moi.Id);
            }));

        // place le livreur au point de rendez-vous quand il se met en ligne
        livreur.MapPut("/me/position", (Position position, HttpContext context, Livreurs livreurs, IPs7Client ps7) =>
            Validation.Position(position) ?? Ps7Endpoints.Appeler(() =>
            {
                var moi = livreurs.Moi(context.User);
                ps7.UpdateDriverPosition(moi.Id, position);
                return ps7.GetDriver(moi.Id);
            })).RequireRateLimiting(Limites.Positions);

        // missions disponibles : liste rafraîchie toutes les 2 s dans l'espace livreur
        livreur.MapGet("/jobs/pending", (IPs7Client ps7) =>
            Ps7Endpoints.Appeler(() => ps7.GetPendingJobs().Select(Ps7Endpoints.EnUtc).OrderBy(j => j.Deadline).ToList()));

        // ses missions en cours : rafraîchies toutes les 2 s dans l'espace livreur
        livreur.MapGet("/jobs", (HttpContext context, Livreurs livreurs, IPs7Client ps7) =>
            Ps7Endpoints.Appeler(() => ps7.GetDriverJobs(livreurs.Moi(context.User).Id).Select(Ps7Endpoints.EnUtc).ToList()));

        // détail d'une mission (trajets, délais) : quand le livreur clique sur une mission disponible
        livreur.MapGet("/jobs/{jobId}", (string jobId, HttpContext context, Livreurs livreurs, IPs7Client ps7) =>
            Ps7Endpoints.AvecId(jobId, id =>
            {
                var details = ps7.GetJobDetails(id, livreurs.Moi(context.User).Id);
                Ps7Endpoints.EnUtc(details.Job);
                return details;
            }));

        // tournée de toutes ses livraisons en cours, recalculée par PS7 depuis sa position. Affichée sur la carte de l'espace livreur
        livreur.MapGet("/tour", (HttpContext context, Livreurs livreurs, IPs7Client ps7) =>
            Ps7Endpoints.Appeler(() => ps7.GetDriverTour(livreurs.Moi(context.User).Id)));

        // le livreur accepte une mission disponible
        livreur.MapPost("/jobs/{jobId}/acceptance", (string jobId, HttpContext context, Livreurs livreurs, IPs7Client ps7) =>
            Ps7Endpoints.AvecId(jobId, id => new { jobId = id, followId = ps7.AcceptJob(id, livreurs.Moi(context.User).Id) }));

        // position du livreur pendant la livraison, envoyée à chaque pas : c'est elle que le client voit bouger sur la page de suivi
        livreur.MapPost("/tracking/{followId}/position", (string followId, Position position, HttpContext context,
            Livreurs livreurs, IPs7Client ps7) =>
            Validation.Position(position) ?? AvecMission(followId, context, livreurs, ps7, job =>
            {
                ps7.UpdateTrackingPosition(job.FollowId!.Value, position);
                return position;
            })).RequireRateLimiting(Limites.Positions);

        // le livreur confirme avoir récupéré le repas au restaurant
        livreur.MapPost("/tracking/{followId}/pickup", (string followId, HttpContext context, Livreurs livreurs,
            IPs7Client ps7) =>
            AvecMission(followId, context, livreurs, ps7, job => Etape(ps7, job, ps7.ConfirmPickup)));

        // le livreur confirme la livraison chez le client
        livreur.MapPost("/tracking/{followId}/delivery", (string followId, HttpContext context, Livreurs livreurs,
            IPs7Client ps7) =>
            AvecMission(followId, context, livreurs, ps7, job => Etape(ps7, job, ps7.CompleteDelivery)));

        // le livreur signale un échec avec un motif. L'échec reste un échec dans PS7 (FAILED + motif, livreur libéré) ; le COO le lit lui-même
        livreur.MapPost("/tracking/{followId}/failure", (string followId, SignalementEchec corps, HttpContext context,
            Livreurs livreurs, IPs7Client ps7) =>
            Validation.Motif(corps.Reason) ?? AvecMission(followId, context, livreurs, ps7,
                job => Etape(ps7, job, id => ps7.ReportFailure(id, corps.Reason))));

        return livreur;
    }

    // routes de l'espace campus (/api/ps7/admin), réservées aux admins. Appelée une fois au démarrage dans Program.cs
    public static RouteGroupBuilder MapCampus(this IEndpointRouteBuilder app)
    {
        var campus = app.MapGroup("/api/ps7/admin");

        // vue du campus : tous les livreurs avec leurs missions + les missions sans livreur. Rafraîchie toutes les 2 s par la page campus
        campus.MapGet("/overview", (IPs7Client ps7) => Ps7Endpoints.Appeler(() => new
        {
            drivers = ps7.GetDrivers()
                .OrderBy(d => d.Name)
                .Select(d => new { driver = d, jobs = ps7.GetDriverJobs(d.Id).Select(Ps7Endpoints.EnUtc).ToList() })
                .ToList(),
            pending = ps7.GetPendingJobs().Select(Ps7Endpoints.EnUtc).OrderBy(j => j.Deadline).ToList(),
        }));

        return campus;
    }

    // fait une étape de la livraison (récupéré, livré, échec) puis renvoie la mission à jour. Utilisée par les routes /tracking
    private static DeliveryJob Etape(IPs7Client ps7, DeliveryJob job, Action<Guid> action)
    {
        action(job.FollowId!.Value);
        return Ps7Endpoints.EnUtc(ps7.GetJobByFollowId(job.FollowId!.Value));
    }

    // lance l'action seulement si l'utilisateur est le livreur de la mission (ou un admin), sinon 403. Utilisée par les routes /tracking
    private static IResult AvecMission(string followId, HttpContext context, Livreurs livreurs, IPs7Client ps7,
        Func<DeliveryJob, object> action)
    {
        if (!Guid.TryParse(followId, out var id))
            return Erreurs.Resultat(StatusCodes.Status400BadRequest, $"L'identifiant « {followId} » n'est pas valide.");
        IResult? refus = null;
        var resultat = Ps7Endpoints.Appeler(() =>
        {
            var job = ps7.GetJobByFollowId(id);
            if (!context.User.IsInRole(Acces.Admin) && job.DriverId != livreurs.Moi(context.User).Id)
            {
                refus = Erreurs.Resultat(StatusCodes.Status403Forbidden, "Cette livraison est suivie par un autre livreur.");
                return job;
            }
            return action(job);
        });
        return refus ?? resultat;
    }
}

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

    public static string Nom(ClaimsPrincipal user) =>
        user.FindFirst("name")?.Value ?? user.Identity?.Name ?? throw new InvalidOperationException("Utilisateur sans nom.");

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
    public static RouteGroupBuilder MapLivreur(this IEndpointRouteBuilder app)
    {
        var livreur = app.MapGroup("/api/ps7/driver");

        livreur.MapGet("/me", (HttpContext context, Livreurs livreurs) =>
            Ps7Endpoints.Appeler(() => livreurs.Moi(context.User)));

        livreur.MapPut("/me/status", (ChangementStatut corps, HttpContext context, Livreurs livreurs, IPs7Client ps7) =>
            Ps7Endpoints.Appeler(() =>
            {
                var moi = livreurs.Moi(context.User);
                ps7.SetDriverStatus(moi.Id, corps.Status);
                return ps7.GetDriver(moi.Id);
            }));

        livreur.MapPut("/me/position", (Position position, HttpContext context, Livreurs livreurs, IPs7Client ps7) =>
            Ps7Endpoints.Appeler(() =>
            {
                var moi = livreurs.Moi(context.User);
                ps7.UpdateDriverPosition(moi.Id, position);
                return ps7.GetDriver(moi.Id);
            }));

        livreur.MapGet("/jobs/pending", (IPs7Client ps7) =>
            Ps7Endpoints.Appeler(() => ps7.GetPendingJobs().Select(Ps7Endpoints.EnUtc).OrderBy(j => j.Deadline).ToList()));

        livreur.MapGet("/jobs", (HttpContext context, Livreurs livreurs, IPs7Client ps7) =>
            Ps7Endpoints.Appeler(() => ps7.GetDriverJobs(livreurs.Moi(context.User).Id).Select(Ps7Endpoints.EnUtc).ToList()));

        livreur.MapGet("/jobs/{jobId}", (string jobId, HttpContext context, Livreurs livreurs, IPs7Client ps7) =>
            Ps7Endpoints.AvecId(jobId, id =>
            {
                var details = ps7.GetJobDetails(id, livreurs.Moi(context.User).Id);
                Ps7Endpoints.EnUtc(details.Job);
                return details;
            }));

        // tournée de toutes ses livraisons en cours, recalculée par PS7 depuis sa position
        livreur.MapGet("/tour", (HttpContext context, Livreurs livreurs, IPs7Client ps7) =>
            Ps7Endpoints.Appeler(() => ps7.GetDriverTour(livreurs.Moi(context.User).Id)));

        livreur.MapPost("/jobs/{jobId}/acceptance", (string jobId, HttpContext context, Livreurs livreurs, IPs7Client ps7) =>
            Ps7Endpoints.AvecId(jobId, id => new { jobId = id, followId = ps7.AcceptJob(id, livreurs.Moi(context.User).Id) }));

        livreur.MapPost("/tracking/{followId}/position", (string followId, Position position, HttpContext context,
            Livreurs livreurs, IPs7Client ps7) =>
            AvecMission(followId, context, livreurs, ps7, job =>
            {
                ps7.UpdateTrackingPosition(job.FollowId!.Value, position);
                return position;
            }));

        livreur.MapPost("/tracking/{followId}/pickup", (string followId, HttpContext context, Livreurs livreurs,
            IPs7Client ps7) =>
            AvecMission(followId, context, livreurs, ps7, job => Etape(ps7, job, ps7.ConfirmPickup)));

        livreur.MapPost("/tracking/{followId}/delivery", (string followId, HttpContext context, Livreurs livreurs,
            IPs7Client ps7) =>
            AvecMission(followId, context, livreurs, ps7, job => Etape(ps7, job, ps7.CompleteDelivery)));

        // l'échec reste un échec dans PS7 (FAILED + motif, livreur libéré) ; le COO le lit lui-même
        livreur.MapPost("/tracking/{followId}/failure", (string followId, SignalementEchec corps, HttpContext context,
            Livreurs livreurs, IPs7Client ps7) =>
            AvecMission(followId, context, livreurs, ps7, job => Etape(ps7, job, id => ps7.ReportFailure(id, corps.Reason))));

        return livreur;
    }

    // vue du campus : tous les livreurs avec leurs missions + les missions sans livreur
    public static RouteGroupBuilder MapCampus(this IEndpointRouteBuilder app)
    {
        var campus = app.MapGroup("/api/ps7/admin");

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

    private static DeliveryJob Etape(IPs7Client ps7, DeliveryJob job, Action<Guid> action)
    {
        action(job.FollowId!.Value);
        return Ps7Endpoints.EnUtc(ps7.GetJobByFollowId(job.FollowId!.Value));
    }

    // seulement le livreur de la mission (ou un admin)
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

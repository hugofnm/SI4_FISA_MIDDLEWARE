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

public static class LivreurEndpoints
{
    // ce qu'on envoie au COO à chaque étape (il veut toute la séquence)
    private static readonly string[] Acceptation = ["ASSIGNED"];
    private static readonly string[] Recuperation = ["AT_PICKUP", "PICKED_UP", "IN_TRANSIT"];
    private static readonly string[] Livraison = ["ARRIVED", "DELIVERED"];
    private static readonly string[] Echec = ["FAILED"];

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

        livreur.MapPost("/jobs/{jobId}/acceptance", async (string jobId, HttpContext context, Livreurs livreurs,
            IPs7Client ps7, CooClient coo, LiensCommandes liens, ILoggerFactory loggers) =>
        {
            if (!Guid.TryParse(jobId, out var id))
                return Erreurs.Resultat(StatusCodes.Status400BadRequest, $"L'identifiant « {jobId} » n'est pas valide.");
            Guid followId = Guid.Empty;
            var resultat = Ps7Endpoints.Appeler(() =>
            {
                followId = ps7.AcceptJob(id, livreurs.Moi(context.User).Id);
                return new { jobId = id, followId };
            });
            if (followId != Guid.Empty)
                await PrevenirCoo(liens.Commande(id), Acceptation, coo, loggers);
            return resultat;
        });

        livreur.MapPost("/tracking/{followId}/position", (string followId, Position position, HttpContext context,
            Livreurs livreurs, IPs7Client ps7) =>
            AvecMission(followId, context, livreurs, ps7, job =>
            {
                ps7.UpdateTrackingPosition(job.FollowId!.Value, position);
                return position;
            }));

        livreur.MapPost("/tracking/{followId}/pickup", (string followId, HttpContext context, Livreurs livreurs,
            IPs7Client ps7, CooClient coo, LiensCommandes liens, ILoggerFactory loggers) =>
            Etape(followId, context, livreurs, ps7, coo, liens, loggers, Recuperation, ps7.ConfirmPickup));

        livreur.MapPost("/tracking/{followId}/delivery", (string followId, HttpContext context, Livreurs livreurs,
            IPs7Client ps7, CooClient coo, LiensCommandes liens, ILoggerFactory loggers) =>
            Etape(followId, context, livreurs, ps7, coo, liens, loggers, Livraison, ps7.CompleteDelivery));

        // PS7 n'a pas d'état "échec" : on termine la mission pour libérer le livreur, et le COO reçoit FAILED
        livreur.MapPost("/tracking/{followId}/failure", (string followId, HttpContext context, Livreurs livreurs,
            IPs7Client ps7, CooClient coo, LiensCommandes liens, ILoggerFactory loggers) =>
            Etape(followId, context, livreurs, ps7, coo, liens, loggers, Echec, ps7.CompleteDelivery));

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

    private static async Task<IResult> Etape(string followId, HttpContext context, Livreurs livreurs, IPs7Client ps7,
        CooClient coo, LiensCommandes liens, ILoggerFactory loggers, string[] statutsCoo, Action<Guid> action)
    {
        DeliveryJob? mission = null;
        var resultat = AvecMission(followId, context, livreurs, ps7, job =>
        {
            action(job.FollowId!.Value);
            mission = Ps7Endpoints.EnUtc(ps7.GetJobByFollowId(job.FollowId!.Value));
            return mission;
        });
        if (mission is not null)
            await PrevenirCoo(liens.Commande(mission.Id), statutsCoo, coo, loggers);
        return resultat;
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

    private static Task PrevenirCoo(Guid? orderId, string[] statuts, CooClient coo, ILoggerFactory loggers) =>
        orderId is Guid commande
            ? coo.StatutsLivraisonAsync(commande, statuts, loggers.CreateLogger("Gateway.Livreur"))
            : Task.CompletedTask;
}

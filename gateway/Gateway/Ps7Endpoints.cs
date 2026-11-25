using System.ServiceModel;
using System.Text.Json;
using Polyveroo.SharedLibrary.Models;

namespace Gateway;

public static class Ps7Endpoints
{
    public static RouteGroupBuilder MapPs7(this IEndpointRouteBuilder app)
    {
        var ps7 = app.MapGroup("/api/ps7");

        // string + TryParse pour avoir un 400 et pas un 404
        ps7.MapGet("/jobs/{jobId}", (string jobId, IPs7Client ps7Client) =>
            AvecId(jobId, id => EnUtc(ps7Client.GetJob(id))));

        // tracé restaurant -> client pour la page de suivi : seulement au client de la commande (ou un admin),
        // et jamais le trajet du livreur jusqu'au restaurant
        ps7.MapGet("/jobs/{jobId}/route", async (string jobId, HttpContext context, IPs7Client ps7Client, CooClient coo) =>
        {
            if (!Guid.TryParse(jobId, out var id))
                return Erreurs.Resultat(StatusCodes.Status400BadRequest, $"L'identifiant « {jobId} » n'est pas valide.");
            DeliveryJob? mission = null;
            var lecture = Appeler(() => mission = ps7Client.GetJob(id));
            if (mission is null)
                return lecture;
            if (!context.User.IsInRole(Acces.Admin))
            {
                if (!Guid.TryParse(mission.Request?.Reference, out var commande))
                    return Erreurs.Resultat(StatusCodes.Status403Forbidden, "Cette mission n'est liée à aucune de vos commandes.");
                var refus = await VerifierCommande(commande, context, coo);
                if (refus is not null)
                    return refus;
            }
            return Appeler(() => ps7Client.ComputeFastestRoute(mission.Request.Pickup, mission.Request.Dropoff));
        });

        ps7.MapGet("/tracking/{followId}", (string followId, IPs7Client ps7Client) =>
            AvecId(followId, id => ps7Client.GetDeliveryStatus(id)));

        ps7.MapGet("/drivers/{driverId}", (string driverId, IPs7Client ps7Client) =>
            AvecId(driverId, id => ps7Client.GetDriver(id)));

        // reference = la commande PolyMiam : PS7 la garde avec la mission, SuiviLivraisons s'en sert pour le COO
        ps7.MapPost("/quotes", async (HttpContext context, IPs7Client ps7Client, CooClient coo) =>
        {
            DeliveryRequest? request;
            try
            {
                request = await context.Request.ReadFromJsonAsync<DeliveryRequest>(context.RequestAborted);
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException)
            {
                request = null;
            }
            if (request is null)
                return Erreurs.Resultat(StatusCodes.Status400BadRequest, "Le corps doit être une demande de livraison en JSON.");

            if (!string.IsNullOrEmpty(request.Reference))
            {
                if (!Guid.TryParse(request.Reference, out var commande))
                    return Erreurs.Resultat(StatusCodes.Status400BadRequest, $"La commande « {request.Reference} » n'est pas valide.");
                var refus = await VerifierCommande(commande, context, coo);
                if (refus is not null)
                    return refus;
            }
            return Appeler(() => ps7Client.RequestQuote(request));
        });

        ps7.MapPost("/quotes/{quoteId}/acceptance", (string quoteId, IPs7Client ps7Client) =>
            AvecId(quoteId, id => EnUtc(ps7Client.AcceptQuote(id))));

        // le client annule d'abord sa commande (/api/coo/orders/{orderId}/cancellation, le COO vérifie le délai de 5 s),
        // puis la mission : elle n'est annulée que si sa commande l'est déjà
        ps7.MapPost("/jobs/{jobId}/cancellation", async (string jobId, HttpContext context, IPs7Client ps7Client,
            CooClient coo) =>
        {
            if (!Guid.TryParse(jobId, out var id))
                return Erreurs.Resultat(StatusCodes.Status400BadRequest, $"L'identifiant « {jobId} » n'est pas valide.");

            if (!context.User.IsInRole(Acces.Admin))
            {
                DeliveryJob? mission = null;
                var lecture = Appeler(() => mission = ps7Client.GetJob(id));
                if (mission is null)
                    return lecture;
                if (!Guid.TryParse(mission.Request?.Reference, out var commande))
                    return Erreurs.Resultat(StatusCodes.Status403Forbidden, "Cette mission n'est liée à aucune de vos commandes.");
                var refus = await VerifierCommande(commande, context, coo, doitEtreAnnulee: true);
                if (refus is not null)
                    return refus;
            }

            return Appeler(() =>
            {
                ps7Client.CancelJob(id);
                return EnUtc(ps7Client.GetJob(id));
            });
        });

        return ps7;
    }

    // null si la commande est bien à l'utilisateur, sinon l'erreur à renvoyer
    private static async Task<IResult?> VerifierCommande(Guid commande, HttpContext context, CooClient coo,
        bool doitEtreAnnulee = false)
    {
        if (context.User.IsInRole(Acces.Admin))
            return null;
        try
        {
            var compte = await coo.CompteAsync(context.User, context.RequestAborted);
            var proprietaire = await coo.ProprietaireAsync(commande.ToString(), context.RequestAborted);
            if (proprietaire.UserId != compte.Id)
                return Erreurs.Resultat(StatusCodes.Status403Forbidden, "Cette commande appartient à un autre utilisateur.");
            if (doitEtreAnnulee && await coo.StatutCommandeAsync(commande, context.RequestAborted) != "CANCELLED")
                return Erreurs.Resultat(StatusCodes.Status409Conflict, "Annulez d'abord la commande.");
            return null;
        }
        catch (Exception e) when (CooClient.EstPanne(e, context))
        {
            return CooClient.Erreur(e);
        }
    }

    internal static IResult AvecId(string valeur, Func<Guid, object> appel)
    {
        if (!Guid.TryParse(valeur, out var id))
            return Erreurs.Resultat(StatusCodes.Status400BadRequest, $"L'identifiant « {valeur} » n'est pas valide.");
        return Appeler(() => appel(id));
    }

    internal static IResult Appeler(Func<object> appel)
    {
        try
        {
            return Results.Ok(appel());
        }
        catch (Exception e) when (Erreur(e) is { } erreur)
        {
            return erreur;
        }
    }

    // FaultException avant CommunicationException (elle en hérite)
    internal static IResult? Erreur(Exception e) => e switch
    {
        FaultException f when f.Message.Contains("introuvable", StringComparison.OrdinalIgnoreCase)
            => Erreurs.Resultat(StatusCodes.Status404NotFound, f.Message),
        FaultException f when f.Message.Contains("ne peut plus", StringComparison.OrdinalIgnoreCase)
            || f.Message.Contains("déjà terminée", StringComparison.OrdinalIgnoreCase)
            => Erreurs.Resultat(StatusCodes.Status409Conflict, f.Message),
        FaultException { Code.IsReceiverFault: true }
            => Erreurs.Resultat(StatusCodes.Status502BadGateway, "Le service PS7 a rencontré une erreur interne."),
        FaultException f => Erreurs.Resultat(StatusCodes.Status400BadRequest, f.Message),
        TimeoutException => Erreurs.Resultat(StatusCodes.Status504GatewayTimeout, "Le service PS7 n'a pas répondu à temps."),
        CommunicationException => Erreurs.Resultat(StatusCodes.Status502BadGateway, "Le service PS7 est injoignable."),
        _ => null,
    };

    // le Kind se perd avec SOAP, on remet Utc pour avoir le Z
    internal static DeliveryJob EnUtc(DeliveryJob job)
    {
        job.Deadline = job.Deadline.Kind == DateTimeKind.Local
            ? job.Deadline.ToUniversalTime()
            : DateTime.SpecifyKind(job.Deadline, DateTimeKind.Utc);
        return job;
    }
}

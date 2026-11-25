using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;

namespace Gateway;

// côté navigateur, PS7 ne sert plus qu'à afficher le tracé de la livraison :
// devis, mission, suivi et annulation passent par le COO (ServiceEndpoints)
public static class Ps7Endpoints
{
    public static RouteGroupBuilder MapPs7(this IEndpointRouteBuilder app)
    {
        var ps7 = app.MapGroup("/api/ps7");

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

        return ps7;
    }

    // contrôle d'accès : null si la commande est bien à l'utilisateur, sinon l'erreur à renvoyer
    private static async Task<IResult?> VerifierCommande(Guid commande, HttpContext context, CooClient coo)
    {
        try
        {
            var compte = await coo.CompteAsync(context.User, context.RequestAborted);
            var proprietaire = await coo.ProprietaireAsync(commande.ToString(), context.RequestAborted);
            if (proprietaire.UserId != compte.Id)
                return Erreurs.Resultat(StatusCodes.Status403Forbidden, "Cette commande appartient à un autre utilisateur.");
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
        job.Deadline = Utc(job.Deadline);
        job.AvailableFrom = Utc(job.AvailableFrom);
        EnUtc(job.Request);
        return job;
    }

    internal static Quote EnUtc(Quote quote)
    {
        quote.ExpiresAt = Utc(quote.ExpiresAt);
        EnUtc(quote.Request);
        return quote;
    }

    private static void EnUtc(DeliveryRequest? request)
    {
        if (request?.DeliverAt is { } heure)
            request.DeliverAt = Utc(heure);
    }

    private static DateTime Utc(DateTime heure) =>
        heure.Kind == DateTimeKind.Local ? heure.ToUniversalTime() : DateTime.SpecifyKind(heure, DateTimeKind.Utc);
}

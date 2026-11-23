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

        ps7.MapGet("/tracking/{followId}", (string followId, IPs7Client ps7Client) =>
            AvecId(followId, id => ps7Client.GetDeliveryStatus(id)));

        ps7.MapGet("/drivers/{driverId}", (string driverId, IPs7Client ps7Client) =>
            AvecId(driverId, id => ps7Client.GetDriver(id)));

        ps7.MapPost("/quotes", async (HttpContext context, IPs7Client ps7Client) =>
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
            return Appeler(() => ps7Client.RequestQuote(request));
        });

        // orderId pour pouvoir renvoyer les statuts du livreur au COO
        ps7.MapPost("/quotes/{quoteId}/acceptance", async (string quoteId, string? orderId, HttpContext context,
            IPs7Client ps7Client, CooClient coo, LiensCommandes liens) =>
        {
            if (!Guid.TryParse(quoteId, out var id))
                return Erreurs.Resultat(StatusCodes.Status400BadRequest, $"L'identifiant « {quoteId} » n'est pas valide.");

            Guid? commande = null;
            if (!string.IsNullOrEmpty(orderId))
            {
                if (!Guid.TryParse(orderId, out var idCommande))
                    return Erreurs.Resultat(StatusCodes.Status400BadRequest, $"La commande « {orderId} » n'est pas valide.");
                try
                {
                    var compte = await coo.CompteAsync(context.User, context.RequestAborted);
                    var proprietaire = await coo.ProprietaireAsync(orderId, context.RequestAborted);
                    if (proprietaire.UserId != compte.Id)
                        return Erreurs.Resultat(StatusCodes.Status403Forbidden, "Cette commande appartient à un autre utilisateur.");
                }
                catch (Exception e) when (CooClient.EstPanne(e, context))
                {
                    return CooClient.Erreur(e);
                }
                commande = idCommande;
            }

            return Appeler(() =>
            {
                var job = EnUtc(ps7Client.AcceptQuote(id));
                if (commande is Guid lien)
                    liens.Lier(job.Id, lien);
                return job;
            });
        });

        // le client annule d'abord sa commande (/api/coo/orders/{orderId}/cancellation, le COO vérifie le délai de 5 s),
        // puis la mission : elle n'est annulée que si la commande l'est déjà
        ps7.MapPost("/jobs/{jobId}/cancellation", async (string jobId, string? orderId, HttpContext context,
            IPs7Client ps7Client, CooClient coo, LiensCommandes liens) =>
        {
            if (!Guid.TryParse(jobId, out var id))
                return Erreurs.Resultat(StatusCodes.Status400BadRequest, $"L'identifiant « {jobId} » n'est pas valide.");

            // la commande liée à la mission, sinon celle donnée (lien perdu si la passerelle a redémarré)
            var lien = liens.Commande(id);
            Guid? commande = lien;
            if (!string.IsNullOrEmpty(orderId))
            {
                if (!Guid.TryParse(orderId, out var idCommande))
                    return Erreurs.Resultat(StatusCodes.Status400BadRequest, $"La commande « {orderId} » n'est pas valide.");
                if (lien is not null && lien != idCommande)
                    return Erreurs.Resultat(StatusCodes.Status403Forbidden, "Cette mission n'est pas celle de la commande.");
                commande = idCommande;
            }
            if (commande is null)
                return Erreurs.Resultat(StatusCodes.Status400BadRequest, "La commande de la mission est obligatoire (?orderId=).");

            if (!context.User.IsInRole(Acces.Admin))
            {
                try
                {
                    var compte = await coo.CompteAsync(context.User, context.RequestAborted);
                    var proprietaire = await coo.ProprietaireAsync(commande.Value.ToString(), context.RequestAborted);
                    if (proprietaire.UserId != compte.Id)
                        return Erreurs.Resultat(StatusCodes.Status403Forbidden, "Cette commande appartient à un autre utilisateur.");
                    if (await coo.StatutCommandeAsync(commande.Value, context.RequestAborted) != "CANCELLED")
                        return Erreurs.Resultat(StatusCodes.Status409Conflict, "Annulez d'abord la commande.");
                }
                catch (Exception e) when (CooClient.EstPanne(e, context))
                {
                    return CooClient.Erreur(e);
                }
            }

            return Appeler(() =>
            {
                ps7Client.CancelJob(id);
                return EnUtc(ps7Client.GetJob(id));
            });
        });

        return ps7;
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

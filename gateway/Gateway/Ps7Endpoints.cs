using System.ServiceModel;
using System.Text.Json;
using Polyveroo.SharedLibrary.Models;

namespace Gateway;

// /api/ps7/... en JSON, traduit en appels SOAP vers les services Polyveroo
public static class Ps7Endpoints
{
    public static RouteGroupBuilder MapPs7(this IEndpointRouteBuilder app)
    {
        var ps7 = app.MapGroup("/api/ps7");

        // identifiants en string + Guid.TryParse : une contrainte {id:guid} donnerait un 404 au lieu d'un 400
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

        ps7.MapPost("/quotes/{quoteId}/acceptance", (string quoteId, IPs7Client ps7Client) =>
            AvecId(quoteId, id => EnUtc(ps7Client.AcceptQuote(id))));

        // pas d'opération d'annulation côté PS7 pour l'instant
        ps7.MapPost("/jobs/{jobId}/cancellation", (string jobId) =>
            Erreurs.Resultat(StatusCodes.Status501NotImplemented, "L'annulation d'une mission n'existe pas encore côté PS7."));

        return ps7;
    }

    private static IResult AvecId(string valeur, Func<Guid, object> appel)
    {
        if (!Guid.TryParse(valeur, out var id))
            return Erreurs.Resultat(StatusCodes.Status400BadRequest, $"L'identifiant « {valeur} » n'est pas valide.");
        return Appeler(() => appel(id));
    }

    // FaultException hérite de CommunicationException : elle doit être attrapée avant
    private static IResult Appeler(Func<object> appel)
    {
        try
        {
            return Results.Ok(appel());
        }
        catch (FaultException e) when (e.Message.Contains("introuvable", StringComparison.OrdinalIgnoreCase))
        {
            return Erreurs.Resultat(StatusCodes.Status404NotFound, e.Message);
        }
        catch (FaultException e) when (e.Code is { IsReceiverFault: true })
        {
            // erreur interne du service, pas une erreur de la requête
            return Erreurs.Resultat(StatusCodes.Status502BadGateway, "Le service PS7 a rencontré une erreur interne.");
        }
        catch (FaultException e)
        {
            return Erreurs.Resultat(StatusCodes.Status400BadRequest, e.Message);
        }
        catch (TimeoutException)
        {
            return Erreurs.Resultat(StatusCodes.Status504GatewayTimeout, "Le service PS7 n'a pas répondu à temps.");
        }
        catch (CommunicationException)
        {
            return Erreurs.Resultat(StatusCodes.Status502BadGateway, "Le service PS7 est injoignable.");
        }
    }

    // après l'aller-retour SOAP la deadline peut revenir en Unspecified : on force l'UTC pour avoir le Z en JSON
    private static DeliveryJob EnUtc(DeliveryJob job)
    {
        job.Deadline = job.Deadline.Kind == DateTimeKind.Local
            ? job.Deadline.ToUniversalTime()
            : DateTime.SpecifyKind(job.Deadline, DateTimeKind.Utc);
        return job;
    }
}

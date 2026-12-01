using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Models;

namespace Gateway;

// accès de service à service pour le COO : c'est lui qui demande le devis, crée, relit et annule la mission PS7.
// Pas de session navigateur ici mais la clé partagée Gateway:CleServiceCoo, et seulement des opérations de livraison.
// La passerelle ne rappelle jamais le COO pour la livraison : il relit lui-même l'état de ses missions.
public static class ServiceEndpoints
{
    public const string EnTeteCle = "X-Service-Key";

    // routes /api/service/ps7 appelées par le COO (Ps7DeliveryProxy), protégées par la clé de service. Appelée une fois au démarrage dans Program.cs
    public static RouteGroupBuilder MapServicePs7(this IEndpointRouteBuilder app)
    {
        var service = app.MapGroup("/api/service/ps7").AddEndpointFilter(VerifierCle);

        // le COO demande un devis de livraison pour une commande
        service.MapPost("/quotes", async (HttpContext context, IPs7Client ps7) =>
        {
            var demande = await LireJson<DeliveryRequest>(context);
            return demande is null
                ? Erreurs.Resultat(StatusCodes.Status400BadRequest, "Le corps doit être une demande de livraison en JSON.")
                : Ps7Endpoints.Appeler(() => Ps7Endpoints.EnUtc(ps7.RequestQuote(demande)));
        });

        // le COO accepte le devis et crée la mission au paiement. Rejouable : un devis déjà accepté renvoie sa mission, jamais une 2e
        service.MapPost("/quotes/{quoteId}/acceptance", (string quoteId, IPs7Client ps7) =>
            Ps7Endpoints.AvecId(quoteId, id => Ps7Endpoints.EnUtc(ps7.AcceptQuote(id))));

        // le COO relit la mission pour mettre à jour l'état de la commande (page de suivi)
        service.MapGet("/jobs/{jobId}", (string jobId, IPs7Client ps7) =>
            Ps7Endpoints.AvecId(jobId, id => Ps7Endpoints.EnUtc(ps7.GetJob(id))));

        // le COO annule la mission quand le client annule sa commande. 409 si le repas est déjà récupéré ou la livraison terminée
        service.MapPost("/jobs/{jobId}/cancellation", (string jobId, IPs7Client ps7) =>
            Ps7Endpoints.AvecId(jobId, id =>
            {
                ps7.CancelJob(id);
                return Ps7Endpoints.EnUtc(ps7.GetJob(id));
            }));

        // le COO lit la position et le nom du livreur pour la page de suivi
        service.MapGet("/tracking/{followId}", (string followId, IPs7Client ps7) =>
            Ps7Endpoints.AvecId(followId, id => ps7.GetDeliveryStatus(id)));

        return service;
    }

    // filtre de chaque route ci-dessus : refuse (401) si l'en-tête X-Service-Key n'est pas la clé du COO
    private static async ValueTask<object?> VerifierCle(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var attendue = context.HttpContext.RequestServices.GetRequiredService<IOptions<GatewayOptions>>().Value.CleServiceCoo;
        if (string.IsNullOrEmpty(attendue))
            return Erreurs.Resultat(StatusCodes.Status503ServiceUnavailable,
                "L'accès du COO à PS7 n'est pas configuré (Gateway:CleServiceCoo).");
        // comparaison en temps constant, sur des empreintes de même longueur
        var recue = SHA256.HashData(Encoding.UTF8.GetBytes(context.HttpContext.Request.Headers[EnTeteCle].ToString()));
        if (!CryptographicOperations.FixedTimeEquals(recue, SHA256.HashData(Encoding.UTF8.GetBytes(attendue))))
            return Erreurs.Resultat(StatusCodes.Status401Unauthorized, "Clé de service absente ou invalide.");
        return await next(context);
    }

    // lit le corps JSON de la requête, null s'il est invalide. Utilisée par /quotes
    private static async Task<T?> LireJson<T>(HttpContext context) where T : class
    {
        try
        {
            return await context.Request.ReadFromJsonAsync<T>(context.RequestAborted);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}

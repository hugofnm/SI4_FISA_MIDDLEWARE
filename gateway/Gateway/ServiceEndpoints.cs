using System.Text.Json;
using Polyveroo.SharedLibrary.Models;

namespace Gateway;

// accès de service à service pour le COO : c'est lui qui demande le devis, crée, relit et annule la mission PS7.
// Pas de session navigateur ici mais un jeton OAuth2 client_credentials que le COO demande à Keycloak (client polymiam-coo) :
// la passerelle vérifie sa signature (clé publique de Keycloak), l'émetteur, l'audience, l'expiration et le rôle ps7-client.
// La passerelle ne rappelle jamais le COO pour la livraison : il relit lui-même l'état de ses missions.
public static class ServiceEndpoints
{
    // routes /api/service/ps7 appelées par le COO (Ps7DeliveryProxy), protégées par le jeton de service. Appelée une fois au démarrage dans Program.cs
    public static RouteGroupBuilder MapServicePs7(this IEndpointRouteBuilder app)
    {
        var service = app.MapGroup("/api/service/ps7")
            .RequireAuthorization(Acces.ServiceCoo)
            .RequireRateLimiting(Limites.Service);

        // le COO demande un devis de livraison pour une commande
        service.MapPost("/quotes", async (HttpContext context, IPs7Client ps7) =>
        {
            var demande = await LireJson<DeliveryRequest>(context);
            if (demande is null)
                return Erreurs.Resultat(StatusCodes.Status400BadRequest, "Le corps doit être une demande de livraison en JSON.");
            // vérifiée ici avant d'aller jusqu'à PS7 (positions, nombre d'articles, poids, urgence, référence)
            var erreurs = demande.Validate();
            return erreurs.Count > 0
                ? Erreurs.Resultat(StatusCodes.Status400BadRequest, string.Join(" ", erreurs))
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

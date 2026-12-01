using System.Text.Json;
using System.Text.Json.Nodes;
using Yarp.ReverseProxy.Model;

namespace Gateway;

// le COO fait confiance au userId, donc on vérifie ici que c'est bien le sien
public sealed class ControleAcces(RequestDelegate next)
{
    public const string CleCompte = "polymiam.compte-coo";

    // avant chaque requête relayée au COO par un utilisateur connecté : retrouve son compte COO (pour les en-têtes X-User-*) puis applique le contrôle de la route. Branché dans Program.cs (MapReverseProxy)
    public async Task InvokeAsync(HttpContext context, CooClient coo)
    {
        var route = context.GetReverseProxyFeature().Route.Config;
        if (route.ClusterId != GatewayRoutes.Coo || context.User.Identity?.IsAuthenticated != true)
        {
            await next(context);
            return;
        }

        try
        {
            var compte = await coo.CompteAsync(context.User, context.RequestAborted);
            context.Items[CleCompte] = compte;

            var controle = route.Metadata?.GetValueOrDefault(Controles.Cle) ?? Controles.Aucun;
            if (!await Verifier(controle, context, compte, coo))
                return;
        }
        catch (Exception e) when (CooClient.EstPanne(e, context))
        {
            await CooClient.Erreur(e).ExecuteAsync(context);
            return;
        }

        await next(context);
    }

    // applique le contrôle déclaré sur la route dans GatewayRoutes (sa commande, ses commandes, son restaurant…). false = refusé, réponse déjà écrite. Appelée par InvokeAsync
    private static async Task<bool> Verifier(string controle, HttpContext context, CompteCoo compte, CooClient coo)
    {
        var admin = context.User.IsInRole(Acces.Admin);
        switch (controle)
        {
            case Controles.Utilisateur:
                if (admin || (Guid.TryParse(Valeur(context, "userId"), out var userId) && userId == compte.Id))
                    return true;
                await Erreurs.Ecrire(context, StatusCodes.Status403Forbidden, "Vous ne pouvez consulter que vos propres commandes.");
                return false;

            case Controles.Commande:
                if (admin)
                    return true;
                var proprietaire = await coo.ProprietaireAsync(Valeur(context, "orderId"), context.RequestAborted);
                if (proprietaire.UserId is null)
                {
                    context.Response.StatusCode = proprietaire.Statut;
                    context.Response.ContentType = proprietaire.TypeContenu ?? "application/json";
                    await context.Response.WriteAsync(proprietaire.Corps ?? "");
                    return false;
                }
                if (proprietaire.UserId == compte.Id)
                    return true;
                await Erreurs.Ecrire(context, StatusCodes.Status403Forbidden, "Cette commande appartient à un autre utilisateur.");
                return false;

            case Controles.CreationCommande:
                return await ImposerUtilisateur(context, compte);

            case Controles.Restaurant:
                if (admin || context.User.FindFirst(Authentification.ClaimRestaurant)?.Value == Valeur(context, "restaurantId"))
                    return true;
                await Erreurs.Ecrire(context, StatusCodes.Status403Forbidden, "Vous ne gérez pas ce restaurant.");
                return false;

            default:
                return true;
        }
    }

    // création d'une commande (premier plat ajouté au panier, via brouillon.js) : force le userId du corps à celui de l'utilisateur connecté. Appelée par Verifier
    private static async Task<bool> ImposerUtilisateur(HttpContext context, CompteCoo compte)
    {
        JsonObject? corps;
        try
        {
            corps = await JsonNode.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted) as JsonObject;
        }
        catch (JsonException)
        {
            corps = null;
        }
        if (corps is null)
        {
            await Erreurs.Ecrire(context, StatusCodes.Status400BadRequest,
                "Le corps doit être un objet JSON, par exemple { \"restaurantId\": \"...\" }.");
            return false;
        }

        if (corps.ContainsKey("userId"))
        {
            var envoye = corps["userId"] is JsonValue valeur && valeur.TryGetValue<string>(out var texte) ? texte : null;
            if (!Guid.TryParse(envoye, out var userId) || userId != compte.Id)
            {
                await Erreurs.Ecrire(context, StatusCodes.Status403Forbidden, "Une commande ne peut être créée que pour vous-même.");
                return false;
            }
        }
        corps["userId"] = compte.Id.ToString();

        var octets = JsonSerializer.SerializeToUtf8Bytes(corps);
        context.Request.Body = new MemoryStream(octets);
        context.Request.ContentLength = octets.Length;
        context.Request.ContentType = "application/json";
        context.Request.Headers.TransferEncoding = default;
        return true;
    }

    // lit un paramètre de l'URL de la route (userId, orderId, restaurantId). Utilisée par Verifier
    private static string Valeur(HttpContext context, string nom) => context.Request.RouteValues[nom]?.ToString() ?? "";
}

using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;

namespace Gateway;

// en-têtes de sécurité sur toutes les réponses (API et pages du front relayées) et taille maximale des corps de requête
public static class SecuriteHttp
{
    // CSP : nos scripts et styles, Leaflet (cdn.jsdelivr.net), Google Fonts, tuiles OpenStreetMap ; aucun script inline,
    // pas d'iframe, connexions (fetch, suivi SSE) seulement vers la passerelle. Keycloak autorisé comme cible de formulaire
    // pour la déconnexion (POST /auth/logout redirige vers Keycloak)
    public static string Csp(string keycloak) => string.Join("; ",
        "default-src 'self'",
        "script-src 'self' https://cdn.jsdelivr.net",
        "style-src 'self' https://cdn.jsdelivr.net https://fonts.googleapis.com",
        "font-src 'self' https://fonts.gstatic.com",
        "img-src 'self' data: https://tile.openstreetmap.org https://*.tile.openstreetmap.org https://cdn.jsdelivr.net",
        "connect-src 'self'",
        "object-src 'none'",
        "base-uri 'self'",
        "frame-ancestors 'none'",
        $"form-action 'self' {keycloak}".TrimEnd());

    // ajoute les en-têtes juste avant l'envoi de chaque réponse (même celles relayées par YARP). Branchée en premier dans Program.cs
    public static IApplicationBuilder UseEnTetesSecurite(this IApplicationBuilder app)
    {
        var options = app.ApplicationServices.GetRequiredService<IOptions<GatewayOptions>>().Value;
        var keycloak = Uri.TryCreate(options.Oidc.Authority, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Authority) : "";
        var csp = Csp(keycloak);

        return app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var enTetes = context.Response.Headers;
                enTetes["X-Content-Type-Options"] = "nosniff";
                enTetes["X-Frame-Options"] = "DENY";
                enTetes["Referrer-Policy"] = "strict-origin-when-cross-origin";
                enTetes["Cross-Origin-Opener-Policy"] = "same-origin";
                enTetes["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
                enTetes.ContentSecurityPolicy = csp;
                // les réponses d'API contiennent des données personnelles : jamais en cache
                if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/auth"))
                    enTetes.CacheControl = enTetes.CacheControl.Count > 0 ? enTetes.CacheControl : "no-store";
                return Task.CompletedTask;
            });
            await next(context);
        });
    }

    // refuse (413) un corps plus grand que Gateway:TailleMaxCorps : Content-Length annoncé, sinon limite de Kestrel pendant
    // la lecture (corps envoyé en morceaux). Branchée dans Program.cs avant l'authentification
    public static IApplicationBuilder UseLimiteCorps(this IApplicationBuilder app)
    {
        var max = app.ApplicationServices.GetRequiredService<IOptions<GatewayOptions>>().Value.TailleMaxCorps;
        return app.Use(async (context, next) =>
        {
            if (context.Request.ContentLength > max)
            {
                await Erreurs.Ecrire(context, StatusCodes.Status413PayloadTooLarge,
                    $"Le corps de la requête dépasse {max / 1024} Ko.");
                return;
            }
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limite)
                limite.MaxRequestBodySize = max;
            await next(context);
        });
    }
}

using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Gateway;

// nouveaux jetons Keycloak et utilisateur relu dans le nouvel id_token (rôles à jour)
public record JetonsRenouveles(string AccessToken, string RefreshToken, string? IdToken, DateTimeOffset Expiration,
    ClaimsPrincipal Utilisateur);

// la session (cookie polymiam.session) garde les jetons Keycloak. Sans ce renouvellement, un compte désactivé ou un rôle
// retiré resterait valable jusqu'à la fin du cookie : ici on demande de nouveaux jetons à Keycloak dès que l'access token
// expire (5 min), et la session est fermée s'il refuse
public sealed class RenouvellementJetons(HttpClient http, IOptionsMonitor<OpenIdConnectOptions> oidc,
    ILogger<RenouvellementJetons> logger)
{
    // on renouvelle un peu avant l'expiration
    public static readonly TimeSpan Marge = TimeSpan.FromSeconds(30);

    // branchée sur l'événement OnValidatePrincipal du cookie (Authentification.cs), à chaque requête d'un utilisateur connecté
    public static async Task ValiderSession(CookieValidatePrincipalContext context)
    {
        if (!DoitRenouveler(context.Properties.GetTokenValue("expires_at"), DateTimeOffset.UtcNow))
            return;

        var service = context.HttpContext.RequestServices.GetRequiredService<RenouvellementJetons>();
        var refreshToken = context.Properties.GetTokenValue("refresh_token");
        var jetons = string.IsNullOrEmpty(refreshToken)
            ? null
            : await service.RenouvelerAsync(refreshToken, context.HttpContext.RequestAborted);
        if (jetons is null)
        {
            // échec sécurisé : sans jetons valides, plus de session (le front reçoit 401 et renvoie vers la connexion)
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        context.Properties.UpdateTokenValue("access_token", jetons.AccessToken);
        context.Properties.UpdateTokenValue("refresh_token", jetons.RefreshToken);
        if (jetons.IdToken is not null)
            context.Properties.UpdateTokenValue("id_token", jetons.IdToken);
        context.Properties.UpdateTokenValue("expires_at", jetons.Expiration.ToString("o", CultureInfo.InvariantCulture));
        context.ReplacePrincipal(jetons.Utilisateur);
        context.ShouldRenew = true;
    }

    // true si l'access token est expiré (ou sur le point de l'être), ou si sa date est illisible
    public static bool DoitRenouveler(string? expiresAt, DateTimeOffset maintenant) =>
        !DateTimeOffset.TryParse(expiresAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expiration)
        || expiration - Marge <= maintenant;

    // grant refresh_token sur le token endpoint de Keycloak, puis vérification du nouvel id_token. null = refusé ou injoignable
    public async Task<JetonsRenouveles?> RenouvelerAsync(string refreshToken, CancellationToken ct)
    {
        var options = oidc.Get(Authentification.Oidc);
        try
        {
            var configuration = await options.ConfigurationManager!.GetConfigurationAsync(ct);
            using var reponse = await http.PostAsync(configuration.TokenEndpoint, new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["refresh_token"] = refreshToken,
                    ["client_id"] = options.ClientId!,
                    ["client_secret"] = options.ClientSecret!,
                }), ct);
            if (!reponse.IsSuccessStatusCode)
            {
                logger.LogInformation("Keycloak refuse de renouveler la session ({Statut}) : déconnexion", (int)reponse.StatusCode);
                return null;
            }

            var jetons = await reponse.Content.ReadFromJsonAsync<ReponseJetons>(ct);
            if (jetons?.AccessToken is null || jetons.RefreshToken is null)
                return null;

            // l'id_token est vérifié comme à la connexion : signature, émetteur, audience (notre client), expiration
            var verification = await new JsonWebTokenHandler().ValidateTokenAsync(jetons.IdToken ?? "", new TokenValidationParameters
            {
                ValidIssuer = configuration.Issuer,
                ValidAudience = options.ClientId,
                IssuerSigningKeys = configuration.SigningKeys,
                NameClaimType = Authentification.ClaimNom,
                RoleClaimType = Authentification.ClaimRoles,
                AuthenticationType = "AuthenticationTypes.Federation",
                ClockSkew = TimeSpan.FromSeconds(30),
            });
            if (!verification.IsValid)
            {
                logger.LogWarning("id_token renouvelé invalide : {Erreur}", verification.Exception?.Message);
                return null;
            }

            return new JetonsRenouveles(jetons.AccessToken, jetons.RefreshToken, jetons.IdToken,
                DateTimeOffset.UtcNow.AddSeconds(jetons.ExpiresIn), new ClaimsPrincipal(verification.ClaimsIdentity));
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException
                                      || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning("Keycloak injoignable pour renouveler la session : {Message}", e.Message);
            return null;
        }
    }

    private sealed record ReponseJetons(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("id_token")] string? IdToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}

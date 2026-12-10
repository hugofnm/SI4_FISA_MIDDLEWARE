using System.Net;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Gateway.Tests;

// renouvellement de la session avec le refresh token Keycloak (compte désactivé, rôle changé)
public class RenouvellementTests
{
    private const string TokenEndpoint = "http://keycloak.test/realms/polymiam/protocol/openid-connect/token";

    // Keycloak de test : répond au token endpoint avec le statut et le corps choisis
    private sealed class FauxKeycloak(Func<HttpRequestMessage, Task<HttpResponseMessage>> reponse) : HttpMessageHandler
    {
        public List<string> Formulaires { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Formulaires.Add(await request.Content!.ReadAsStringAsync(ct));
            return await reponse(request);
        }
    }

    private sealed class Moniteur(OpenIdConnectOptions options) : IOptionsMonitor<OpenIdConnectOptions>
    {
        public OpenIdConnectOptions CurrentValue => options;
        public OpenIdConnectOptions Get(string? name) => options;
        public IDisposable? OnChange(Action<OpenIdConnectOptions, string?> listener) => null;
    }

    private static RenouvellementJetons Service(FauxKeycloak keycloak)
    {
        var configuration = new OpenIdConnectConfiguration { Issuer = JetonsTest.Emetteur, TokenEndpoint = TokenEndpoint };
        configuration.SigningKeys.Add(JetonsTest.CleKeycloak);
        var options = new OpenIdConnectOptions
        {
            ClientId = "polymiam-gateway",
            ClientSecret = "secret-de-test",
            ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration),
        };
        return new RenouvellementJetons(new HttpClient(keycloak), new Moniteur(options), NullLogger<RenouvellementJetons>.Instance);
    }

    private static string IdToken(string[] roles, SecurityKey? cle = null) => JetonsTest.Jeton(new Dictionary<string, object>
    {
        ["sub"] = "1234",
        [Authentification.ClaimNom] = "alice",
        [Authentification.ClaimRoles] = roles,
    }, "polymiam-gateway", cle: cle);

    private static Func<HttpRequestMessage, Task<HttpResponseMessage>> Reponse(HttpStatusCode statut, string corps) =>
        _ => Task.FromResult(new HttpResponseMessage(statut) { Content = new StringContent(corps, Encoding.UTF8, "application/json") });

    private static string Jetons(string idToken) =>
        $"{{\"access_token\":\"nouvel-access\",\"refresh_token\":\"nouveau-refresh\",\"id_token\":\"{idToken}\",\"expires_in\":300}}";

    [Theory]
    [InlineData(null, true)]
    [InlineData("pas une date", true)]
    [InlineData("2026-12-09T12:00:20+00:00", true)]
    [InlineData("2026-12-09T12:05:00+00:00", false)]
    public void Renews_ShortlyBeforeExpiry(string? expiration, bool attendu)
    {
        Assert.Equal(attendu, RenouvellementJetons.DoitRenouveler(expiration, DateTimeOffset.Parse("2026-12-09T12:00:00+00:00")));
    }

    [Fact]
    public async Task Refresh_GivesNewTokens_AndTheCurrentRoles()
    {
        var keycloak = new FauxKeycloak(Reponse(HttpStatusCode.OK, Jetons(IdToken(["restaurateur"]))));

        var jetons = await Service(keycloak).RenouvelerAsync("ancien-refresh", CancellationToken.None);

        Assert.NotNull(jetons);
        Assert.Equal("nouvel-access", jetons.AccessToken);
        Assert.Equal("nouveau-refresh", jetons.RefreshToken);
        Assert.Equal("alice", jetons.Utilisateur.Identity!.Name);
        Assert.True(jetons.Utilisateur.IsInRole("restaurateur"));
        var formulaire = keycloak.Formulaires.Single();
        Assert.Contains("grant_type=refresh_token", formulaire);
        Assert.Contains("refresh_token=ancien-refresh", formulaire);
        Assert.Contains("client_id=polymiam-gateway", formulaire);
    }

    [Fact]
    public async Task RefusedOrUnreachableKeycloak_OrForgedIdToken_GiveNothing()
    {
        // session révoquée ou compte désactivé
        var refus = new FauxKeycloak(Reponse(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\"}"));
        var panne = new FauxKeycloak(_ => throw new HttpRequestException("connexion refusée"));
        var falsifie = new FauxKeycloak(Reponse(HttpStatusCode.OK, Jetons(IdToken(["admin"], JetonsTest.AutreCle))));

        Assert.Null(await Service(refus).RenouvelerAsync("refresh", CancellationToken.None));
        Assert.Null(await Service(panne).RenouvelerAsync("refresh", CancellationToken.None));
        Assert.Null(await Service(falsifie).RenouvelerAsync("refresh", CancellationToken.None));
    }

    private static CookieValidatePrincipalContext Contexte(RenouvellementJetons service, string expiration)
    {
        var services = new ServiceCollection().AddLogging().AddSingleton(service);
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        var http = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        var proprietes = new AuthenticationProperties();
        proprietes.StoreTokens(
        [
            new AuthenticationToken { Name = "access_token", Value = "ancien-access" },
            new AuthenticationToken { Name = "refresh_token", Value = "ancien-refresh" },
            new AuthenticationToken { Name = "id_token", Value = "ancien-id" },
            new AuthenticationToken { Name = "expires_at", Value = expiration },
        ]);
        var utilisateur = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(Authentification.ClaimNom, "alice"), new Claim(Authentification.ClaimRoles, "admin")],
            "AuthenticationTypes.Federation", Authentification.ClaimNom, Authentification.ClaimRoles));
        var schema = new AuthenticationScheme(CookieAuthenticationDefaults.AuthenticationScheme, null, typeof(CookieAuthenticationHandler));
        return new CookieValidatePrincipalContext(http, schema, new CookieAuthenticationOptions(),
            new AuthenticationTicket(utilisateur, proprietes, schema.Name));
    }

    [Fact]
    public async Task ExpiredSession_IsRenewed_WithTheNewRoles()
    {
        var keycloak = new FauxKeycloak(Reponse(HttpStatusCode.OK, Jetons(IdToken(["restaurateur"]))));
        var contexte = Contexte(Service(keycloak), DateTimeOffset.UtcNow.AddMinutes(-1).ToString("o"));

        await RenouvellementJetons.ValiderSession(contexte);

        Assert.True(contexte.ShouldRenew);
        Assert.False(contexte.Principal!.IsInRole("admin"));
        Assert.True(contexte.Principal.IsInRole("restaurateur"));
        Assert.Equal("nouveau-refresh", contexte.Properties.GetTokenValue("refresh_token"));
    }

    [Fact]
    public async Task SessionRefusedByKeycloak_IsClosed()
    {
        var keycloak = new FauxKeycloak(Reponse(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\"}"));
        var contexte = Contexte(Service(keycloak), DateTimeOffset.UtcNow.AddMinutes(-1).ToString("o"));

        await RenouvellementJetons.ValiderSession(contexte);

        Assert.Null(contexte.Principal);
        Assert.Contains(contexte.HttpContext.Response.Headers.SetCookie, cookie => cookie!.Contains("expires=Thu, 01 Jan 1970"));
    }

    [Fact]
    public async Task ValidSession_DoesNotCallKeycloak()
    {
        var keycloak = new FauxKeycloak(Reponse(HttpStatusCode.OK, "{}"));
        var contexte = Contexte(Service(keycloak), DateTimeOffset.UtcNow.AddMinutes(4).ToString("o"));

        await RenouvellementJetons.ValiderSession(contexte);

        Assert.Empty(keycloak.Formulaires);
        Assert.True(contexte.Principal!.IsInRole("admin"));
    }
}

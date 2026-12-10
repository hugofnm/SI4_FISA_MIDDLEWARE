using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using System.Security.Cryptography;
using Xunit;

namespace Gateway.Tests;

public sealed class PasserelleFactory(string frontUrl, string cooUrl, FauxPs7 ps7, string? surcharge = null,
    FauxBroker? broker = null, IDictionary<string, string?>? reglages = null)
    : WebApplicationFactory<Program>
{
    public JournalTest Journal { get; } = new();
    public FauxBroker Broker { get; } = broker ?? new FauxBroker();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureLogging(logging => logging.AddProvider(Journal));
        builder.UseSetting("Gateway:FrontUrl", surcharge ?? frontUrl);
        builder.UseSetting("Gateway:CooUrl", cooUrl);
        builder.UseSetting("Gateway:QuoteServiceUrl", "http://127.0.0.1:1/QuoteService.svc");
        builder.UseSetting("Gateway:JobServiceUrl", "http://127.0.0.1:1/JobService.svc");
        builder.UseSetting("Gateway:DriverServiceUrl", "http://127.0.0.1:1/DriverService.svc");
        builder.UseSetting("Gateway:TrackingServiceUrl", "http://127.0.0.1:1/TrackingService.svc");
        // limites très hautes : les tests partagent les mêmes utilisateurs (LimitesTests les baisse)
        builder.UseSetting("Gateway:Limites:ApiRafale", "100000");
        builder.UseSetting("Gateway:Limites:ApiParSeconde", "100000");
        builder.UseSetting("Gateway:Limites:ConnexionParMinute", "100000");
        builder.UseSetting("Gateway:Limites:ServiceRafale", "100000");
        builder.UseSetting("Gateway:Limites:ServiceParSeconde", "100000");
        builder.UseSetting("Gateway:Limites:PositionsRafale", "100000");
        builder.UseSetting("Gateway:Limites:PositionsParSeconde", "100000");
        builder.UseSetting("Gateway:Limites:SuivisSimultanes", "100");
        builder.UseSetting("Gateway:SuiviBattement", "00:00:00.200");
        foreach (var (cle, valeur) in reglages ?? new Dictionary<string, string?>())
            builder.UseSetting(cle, valeur);
        builder.UseSetting("Gateway:LivreurAutoPause", "00:00:00.010");
        builder.UseSetting("Gateway:Oidc:Authority", "http://keycloak.test/realms/polymiam");
        builder.UseSetting("Gateway:Oidc:ClientId", "polymiam-gateway");
        builder.UseSetting("Gateway:Oidc:ClientSecret", "secret-de-test");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPs7Client>();
            services.AddSingleton<IPs7Client>(ps7);
            services.RemoveAll<ISuiviBroker>();
            services.AddSingleton<ISuiviBroker>(Broker);

            services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, AuthTest>(AuthTest.Schema, _ => { });
            services.PostConfigure<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme,
                options => options.ForwardAuthenticate = AuthTest.Schema);

            // pas de Keycloak dans les tests
            services.Configure<OpenIdConnectOptions>(Authentification.Oidc, options => options.Configuration = new OpenIdConnectConfiguration
            {
                Issuer = "http://keycloak.test/realms/polymiam",
                AuthorizationEndpoint = "http://keycloak.test/realms/polymiam/protocol/openid-connect/auth",
                EndSessionEndpoint = "http://keycloak.test/realms/polymiam/protocol/openid-connect/logout",
            });

            // jeton du COO : signé par la clé « Keycloak » des tests, sans aller chercher le JWKS
            services.Configure<JwtBearerOptions>(Authentification.Service, options =>
            {
                var configuration = new OpenIdConnectConfiguration { Issuer = JetonsTest.Emetteur };
                configuration.SigningKeys.Add(JetonsTest.CleKeycloak);
                options.Configuration = configuration;
            });
        });
    }
}

// jetons signés comme ceux de Keycloak, pour le COO (client_credentials) et le renouvellement de session
public static class JetonsTest
{
    public const string Emetteur = "http://keycloak.test/realms/polymiam";
    public static readonly RsaSecurityKey CleKeycloak = new(RSA.Create(2048)) { KeyId = "cle-keycloak" };
    public static readonly RsaSecurityKey AutreCle = new(RSA.Create(2048)) { KeyId = "cle-keycloak" };

    public static string Jeton(IDictionary<string, object> claims, string? audience, DateTime? expiration = null,
        SecurityKey? cle = null, string emetteur = Emetteur)
    {
        var fin = expiration ?? DateTime.UtcNow.AddMinutes(5);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = emetteur,
            Audience = audience,
            IssuedAt = fin.AddMinutes(-10),
            NotBefore = fin.AddMinutes(-10),
            Expires = fin,
            Claims = claims,
            SigningCredentials = new SigningCredentials(cle ?? CleKeycloak, SecurityAlgorithms.RsaSha256),
        });
    }

    // jeton client_credentials du COO tel que Keycloak le donne (audience polymiam-gateway, rôle ps7-client)
    public static string Coo(string? audience = "polymiam-gateway", string[]? roles = null, DateTime? expiration = null,
        SecurityKey? cle = null, string emetteur = Emetteur) =>
        Jeton(new Dictionary<string, object>
        {
            ["azp"] = "polymiam-coo",
            ["sub"] = "service-account-polymiam-coo",
            ["roles"] = roles ?? [Acces.RoleServiceCoo],
        }, audience, expiration, cle, emetteur);
}

public sealed class PasserelleFixture : IAsyncLifetime
{
    public FauxServeur Coo { get; private set; } = null!;
    public FauxServeur Front { get; private set; } = null!;
    public FauxPs7 Ps7 { get; } = new();
    public PasserelleFactory Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Coo = await FauxServeur.DemarrerAsync(FauxCoo.Routes);
        Front = await FauxServeur.DemarrerAsync(FauxFront.Routes);
        Factory = new PasserelleFactory(Front.Url, Coo.Url, Ps7);
    }

    public HttpClient Client(string? utilisateur = null, string? roles = null, string? restaurant = null)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (utilisateur is not null)
            client.DefaultRequestHeaders.Add("X-Test-User", utilisateur);
        if (roles is not null)
            client.DefaultRequestHeaders.Add("X-Test-Roles", roles);
        if (restaurant is not null)
            client.DefaultRequestHeaders.Add("X-Test-Restaurant", restaurant);
        return client;
    }

    // le COO : pas de session, un jeton client_credentials (valide par défaut)
    public HttpClient ServiceCoo(string? jeton = "")
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (jeton is not null)
            client.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", jeton.Length == 0 ? JetonsTest.Coo() : jeton);
        return client;
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await Coo.DisposeAsync();
        await Front.DisposeAsync();
    }
}

[CollectionDefinition(Nom)]
public sealed class PasserelleCollection : ICollectionFixture<PasserelleFixture>
{
    public const string Nom = "passerelle";
}

// garde les messages de Gateway.Trace pour les tests
public sealed class JournalTest : ILoggerProvider
{
    public System.Collections.Concurrent.ConcurrentQueue<string> Lignes { get; } = new();

    public ILogger CreateLogger(string categorie) => new Enregistreur(categorie == "Gateway.Trace" ? Lignes : null);

    public void Dispose() { }

    private sealed class Enregistreur(System.Collections.Concurrent.ConcurrentQueue<string>? lignes) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => lignes is not null;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            lignes?.Enqueue(formatter(state, exception));
    }
}

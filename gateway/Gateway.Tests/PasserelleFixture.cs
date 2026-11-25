using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Xunit;

namespace Gateway.Tests;

public sealed class PasserelleFactory(string frontUrl, string cooUrl, FauxPs7 ps7, string? surcharge = null)
    : WebApplicationFactory<Program>
{
    public JournalTest Journal { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureLogging(logging => logging.AddProvider(Journal));
        builder.UseSetting("Gateway:FrontUrl", surcharge ?? frontUrl);
        builder.UseSetting("Gateway:CooUrl", cooUrl);
        builder.UseSetting("Gateway:QuoteServiceUrl", "http://127.0.0.1:1/QuoteService.svc");
        builder.UseSetting("Gateway:JobServiceUrl", "http://127.0.0.1:1/JobService.svc");
        builder.UseSetting("Gateway:DriverServiceUrl", "http://127.0.0.1:1/DriverService.svc");
        builder.UseSetting("Gateway:TrackingServiceUrl", "http://127.0.0.1:1/TrackingService.svc");
        builder.UseSetting("Gateway:CleServiceCoo", PasserelleFixture.CleCoo);
        builder.UseSetting("Gateway:LivreurAutoPause", "00:00:00.010");
        builder.UseSetting("Gateway:Oidc:Authority", "http://keycloak.test/realms/polymiam");
        builder.UseSetting("Gateway:Oidc:ClientId", "polymiam-gateway");
        builder.UseSetting("Gateway:Oidc:ClientSecret", "secret-de-test");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPs7Client>();
            services.AddSingleton<IPs7Client>(ps7);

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
        });
    }
}

public sealed class PasserelleFixture : IAsyncLifetime
{
    public const string CleCoo = "cle-du-coo-pour-les-tests";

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

    // le COO : pas de session, la clé de service
    public HttpClient ServiceCoo(string? cle = CleCoo)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (cle is not null)
            client.DefaultRequestHeaders.Add(ServiceEndpoints.EnTeteCle, cle);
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

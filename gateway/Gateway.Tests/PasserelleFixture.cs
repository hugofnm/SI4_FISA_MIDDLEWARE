using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Xunit;

namespace Gateway.Tests;

public sealed class PasserelleFactory(string frontUrl, string cooUrl, FauxPs7 ps7, string? surcharge = null)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Gateway:FrontUrl", surcharge ?? frontUrl);
        builder.UseSetting("Gateway:CooUrl", cooUrl);
        builder.UseSetting("Gateway:QuoteServiceUrl", "http://127.0.0.1:1/QuoteService.svc");
        builder.UseSetting("Gateway:JobServiceUrl", "http://127.0.0.1:1/JobService.svc");
        builder.UseSetting("Gateway:DriverServiceUrl", "http://127.0.0.1:1/DriverService.svc");
        builder.UseSetting("Gateway:TrackingServiceUrl", "http://127.0.0.1:1/TrackingService.svc");
        builder.UseSetting("Gateway:Oidc:Authority", "http://keycloak.test/realms/polymiam");
        builder.UseSetting("Gateway:Oidc:ClientId", "polymiam-gateway");
        builder.UseSetting("Gateway:Oidc:ClientSecret", "secret-de-test");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPs7Client>();
            services.AddSingleton<IPs7Client>(ps7);

            // l'utilisateur vient des en-têtes X-Test-*, le reste (401/403 en JSON) reste celui du cookie
            services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, AuthTest>(AuthTest.Schema, _ => { });
            services.PostConfigure<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme,
                options => options.ForwardAuthenticate = AuthTest.Schema);

            // pas de Keycloak dans les tests : configuration OIDC fixe
            services.Configure<OpenIdConnectOptions>(Authentification.Oidc, options => options.Configuration = new OpenIdConnectConfiguration
            {
                Issuer = "http://keycloak.test/realms/polymiam",
                AuthorizationEndpoint = "http://keycloak.test/realms/polymiam/protocol/openid-connect/auth",
                EndSessionEndpoint = "http://keycloak.test/realms/polymiam/protocol/openid-connect/logout",
            });
        });
    }
}

// un COO et un front factices partagés par tous les tests de la collection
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

using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace Gateway.Tests;

// limitation de débit : une passerelle à part, avec des limites basses
public sealed class LimitesTests : IAsyncLifetime
{
    private FauxServeur _coo = null!;
    private FauxServeur _front = null!;
    private PasserelleFactory _factory = null!;
    private readonly FauxPs7 _ps7 = new();

    public async Task InitializeAsync()
    {
        _coo = await FauxServeur.DemarrerAsync(FauxCoo.Routes);
        _front = await FauxServeur.DemarrerAsync(FauxFront.Routes);
        _factory = new PasserelleFactory(_front.Url, _coo.Url, _ps7, reglages: new Dictionary<string, string?>
        {
            ["Gateway:Limites:ApiRafale"] = "3",
            ["Gateway:Limites:ApiParSeconde"] = "1",
            ["Gateway:Limites:ConnexionParMinute"] = "2",
            ["Gateway:Limites:ServiceRafale"] = "2",
            ["Gateway:Limites:ServiceParSeconde"] = "1",
            ["Gateway:Limites:PositionsRafale"] = "2",
            ["Gateway:Limites:PositionsParSeconde"] = "1",
            ["Gateway:Limites:SuivisSimultanes"] = "1",
            ["Gateway:SuiviBattement"] = "00:00:05",
        });
    }

    private HttpClient Client(string? utilisateur = null, string? roles = null)
    {
        var client = _factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (utilisateur is not null)
            client.DefaultRequestHeaders.Add("X-Test-User", utilisateur);
        if (roles is not null)
            client.DefaultRequestHeaders.Add("X-Test-Roles", roles);
        return client;
    }

    private static async Task<List<HttpStatusCode>> Envoyer(int nombre, Func<Task<HttpResponseMessage>> requete)
    {
        var statuts = new List<HttpStatusCode>();
        for (var i = 0; i < nombre; i++)
            statuts.Add((await requete()).StatusCode);
        return statuts;
    }

    [Fact]
    public async Task TooManyApiCalls_Give429InJsonWithRetryAfter()
    {
        var alice = Client("alice");
        HttpResponseMessage? refus = null;
        for (var i = 0; i < 10 && refus is null; i++)
        {
            var reponse = await alice.GetAsync("/api/coo/restaurants");
            if (reponse.StatusCode == HttpStatusCode.TooManyRequests)
                refus = reponse;
        }

        Assert.NotNull(refus);
        Assert.NotNull(refus.Headers.RetryAfter);
        Assert.Equal("Trop de requêtes, réessayez dans quelques secondes.", (await refus.Content.ReadFromJsonAsync<ErreurApi>())!.Message);
        // chaque utilisateur a son propre compteur
        Assert.Equal(HttpStatusCode.OK, (await Client("bob").GetAsync("/api/coo/restaurants")).StatusCode);
    }

    [Fact]
    public async Task SitePages_AreNotLimited()
    {
        var statuts = await Envoyer(10, () => Client().GetAsync("/"));

        Assert.All(statuts, statut => Assert.Equal(HttpStatusCode.OK, statut));
    }

    [Fact]
    public async Task LoginAttempts_AreLimitedPerAddress()
    {
        var statuts = await Envoyer(3, () => Client().GetAsync("/auth/login"));

        Assert.Equal([HttpStatusCode.Redirect, HttpStatusCode.Redirect, HttpStatusCode.TooManyRequests], statuts);
    }

    [Fact]
    public async Task CooServiceCalls_AreLimited()
    {
        var coo = Client();
        coo.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", JetonsTest.Coo());

        var statuts = await Envoyer(4, () => coo.GetAsync($"/api/service/ps7/jobs/{FauxPs7.JobConnu}"));

        Assert.Contains(HttpStatusCode.TooManyRequests, statuts);
    }

    [Fact]
    public async Task DriverPositions_AreLimited()
    {
        var leo = Client("leo", "livreur");

        var statuts = await Envoyer(4, () => leo.PutAsJsonAsync("/api/ps7/driver/me/position", new { latitude = 48.84, longitude = 2.35 }));

        Assert.Equal(HttpStatusCode.OK, statuts[0]);
        Assert.Contains(HttpStatusCode.TooManyRequests, statuts);
    }

    [Fact]
    public async Task OnlyOneTrackingStreamAtATime()
    {
        var alice = Client("alice");
        using var premier = await alice.GetAsync($"/api/suivi/{FauxCoo.CommandeAliceEnCours}", HttpCompletionOption.ResponseHeadersRead);
        var second = await Client("alice").GetAsync($"/api/suivi/{FauxCoo.CommandeAliceEnCours}", HttpCompletionOption.ResponseHeadersRead);

        Assert.Equal(HttpStatusCode.OK, premier.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _coo.DisposeAsync();
        await _front.DisposeAsync();
    }
}

using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace Gateway.Tests;

[Collection(PasserelleCollection.Nom)]
public class RelaisTests(PasserelleFixture passerelle)
{
    [Fact]
    public async Task Front_IsRelayedForPagesAndUnknownFiles()
    {
        var client = passerelle.Client();

        var accueil = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, accueil.StatusCode);
        Assert.Contains("accueil", await accueil.Content.ReadAsStringAsync());

        var inconnue = await client.GetAsync("/pages/inconnue/");
        Assert.Equal(HttpStatusCode.NotFound, inconnue.StatusCode);
        Assert.Equal("text/html", inconnue.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task UnknownApiRoute_IsJson404_NotTheFrontPage()
    {
        var reponse = await passerelle.Client().GetAsync("/api/inconnu");

        Assert.Equal(HttpStatusCode.NotFound, reponse.StatusCode);
        var erreur = await reponse.Content.ReadFromJsonAsync<ErreurApi>();
        Assert.Equal(404, erreur!.Status);
        Assert.Contains("/api/inconnu", erreur.Message);
    }

    [Fact]
    public async Task Restaurants_AreRelayedWithoutCooPrefixAndWithRepeatedQuery()
    {
        var reponse = await passerelle.Client().GetAsync("/api/coo/restaurants?cuisine=Italien&cuisine=Japonais");

        Assert.Equal(HttpStatusCode.OK, reponse.StatusCode);
        var recue = passerelle.Coo.Derniere("/api/restaurants?");
        Assert.NotNull(recue);
        Assert.Equal("/api/restaurants?cuisine=Italien&cuisine=Japonais", recue.CheminEtQuery);
    }

    [Theory]
    [InlineData("/api/coo/restaurants/la-tavola/image", "/api/restaurants/la-tavola/image")]
    [InlineData("/api/coo/dishes/rigatoni/image", "/api/dishes/rigatoni/image")]
    public async Task Photos_AreRelayedWithoutLogin(string chemin, string cheminCoo)
    {
        var reponse = await passerelle.Client().GetAsync(chemin);

        Assert.Equal(HttpStatusCode.OK, reponse.StatusCode);
        Assert.Equal("image/jpeg", reponse.Content.Headers.ContentType?.MediaType);
        Assert.Equal([0xFF, 0xD8, 0xFF], await reponse.Content.ReadAsByteArrayAsync());
        Assert.NotNull(passerelle.Coo.Derniere(cheminCoo));
    }

    [Fact]
    public async Task DeliveryCallback_IsNeverExposed()
    {
        var reponse = await passerelle.Client("alice").PostAsJsonAsync("/api/coo/deliveries/42/status", new { status = "DELIVERED" });

        Assert.Equal(HttpStatusCode.NotFound, reponse.StatusCode);
        Assert.Null(passerelle.Coo.Derniere("/api/deliveries"));
    }

    [Fact]
    public async Task UnlistedMethod_OnAllowedPath_IsNotRelayed()
    {
        var reponse = await passerelle.Client("alice", "admin").DeleteAsync("/api/coo/users");

        Assert.Equal(HttpStatusCode.NotFound, reponse.StatusCode);
    }

    [Fact]
    public async Task CooDown_Gives502Json()
    {
        await using var factory = new PasserelleFactory(passerelle.Front.Url, "http://127.0.0.1:1", passerelle.Ps7);
        var client = factory.CreateClient();

        var reponse = await client.GetAsync("/api/coo/restaurants");

        Assert.Equal(HttpStatusCode.BadGateway, reponse.StatusCode);
        var erreur = await reponse.Content.ReadFromJsonAsync<ErreurApi>();
        Assert.Equal("Le service de commande est injoignable.", erreur!.Message);
    }

    [Fact]
    public void InvalidUrl_PreventsStartup_WithClearMessage()
    {
        using var factory = new PasserelleFactory(passerelle.Front.Url, passerelle.Coo.Url, passerelle.Ps7, surcharge: "pas-une-url");

        var erreur = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Gateway:FrontUrl doit être une adresse http(s) complète", erreur.ToString());
    }
}

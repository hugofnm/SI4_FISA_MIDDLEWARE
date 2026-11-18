using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Gateway.Tests;

[Collection(PasserelleCollection.Nom)]
public class LivreurTests(PasserelleFixture passerelle)
{
    private HttpClient Livreur(string nom = "leo") => passerelle.Client(nom, "livreur");

    [Fact]
    public async Task Client_CannotUseDriverOrCampusRoutes()
    {
        var alice = passerelle.Client("alice");

        Assert.Equal(HttpStatusCode.Forbidden, (await alice.GetAsync("/api/ps7/driver/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Livreur().GetAsync("/api/ps7/admin/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await passerelle.Client().GetAsync("/api/ps7/driver/jobs/pending")).StatusCode);
    }

    [Fact]
    public async Task Me_CreatesTheDriverOnce()
    {
        var client = Livreur("sam");

        var premier = await client.GetFromJsonAsync<JsonElement>("/api/ps7/driver/me");
        var second = await client.GetFromJsonAsync<JsonElement>("/api/ps7/driver/me");

        Assert.Equal("sam", premier.GetProperty("name").GetString());
        Assert.Equal(premier.GetProperty("id").GetString(), second.GetProperty("id").GetString());
        Assert.Single(passerelle.Ps7.Livreurs.Values, d => d.Name == "sam");

        var statut = await client.PutAsJsonAsync("/api/ps7/driver/me/status", new { status = "AVAILABLE" });
        Assert.Equal("AVAILABLE", (await statut.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task FullDelivery_IsSentToTheCoo()
    {
        // alice accepte un devis pour sa commande
        var acceptation = await passerelle.Client("alice")
            .PostAsync($"/api/ps7/quotes/{FauxPs7.QuoteConnu}/acceptance?orderId={FauxCoo.CommandeAlice}", null);
        Assert.Equal(HttpStatusCode.OK, acceptation.StatusCode);
        var jobId = (await acceptation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();

        var leo = Livreur();
        var attente = await leo.GetFromJsonAsync<JsonElement>("/api/ps7/driver/jobs/pending");
        Assert.Contains(attente.EnumerateArray(), j => j.GetProperty("id").GetString() == jobId);

        var prise = await leo.PostAsync($"/api/ps7/driver/jobs/{jobId}/acceptance", null);
        Assert.Equal(HttpStatusCode.OK, prise.StatusCode);
        var followId = (await prise.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("followId").GetString();
        Assert.Contains("ASSIGNED", passerelle.Coo.Derniere($"/api/deliveries/{FauxCoo.CommandeAlice}/status")!.Corps);

        var position = await leo.PostAsJsonAsync($"/api/ps7/driver/tracking/{followId}/position",
            new { latitude = 43.6158, longitude = 7.0733 });
        Assert.Equal(HttpStatusCode.OK, position.StatusCode);

        // un autre livreur ne touche pas à la livraison de leo
        var autre = await Livreur("ines").PostAsync($"/api/ps7/driver/tracking/{followId}/pickup", null);
        Assert.Equal(HttpStatusCode.Forbidden, autre.StatusCode);

        await leo.PostAsync($"/api/ps7/driver/tracking/{followId}/pickup", null);
        var livraison = await leo.PostAsync($"/api/ps7/driver/tracking/{followId}/delivery", null);
        Assert.Equal("DELIVERED", (await livraison.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        var statuts = passerelle.Coo.Requetes
            .Where(r => r.CheminEtQuery == $"/api/deliveries/{FauxCoo.CommandeAlice}/status")
            .Select(r => JsonDocument.Parse(r.Corps).RootElement.GetProperty("status").GetString())
            .ToList();
        Assert.Equal(["ASSIGNED", "AT_PICKUP", "PICKED_UP", "IN_TRANSIT", "ARRIVED", "DELIVERED"], statuts.TakeLast(6));
    }

    [Fact]
    public async Task QuoteAcceptance_ForSomeoneElsesOrder_IsForbidden()
    {
        var reponse = await passerelle.Client("alice")
            .PostAsync($"/api/ps7/quotes/{FauxPs7.QuoteConnu}/acceptance?orderId={FauxCoo.CommandeBob}", null);

        Assert.Equal(HttpStatusCode.Forbidden, reponse.StatusCode);
    }

    [Fact]
    public async Task Overview_ListsDriversAndPendingJobs()
    {
        await Livreur("zoe").GetAsync("/api/ps7/driver/me");

        var vue = await passerelle.Client("admin-campus", "admin").GetFromJsonAsync<JsonElement>("/api/ps7/admin/overview");

        Assert.Contains(vue.GetProperty("drivers").EnumerateArray(),
            d => d.GetProperty("driver").GetProperty("name").GetString() == "zoe");
        Assert.Equal(JsonValueKind.Array, vue.GetProperty("pending").ValueKind);
    }
}

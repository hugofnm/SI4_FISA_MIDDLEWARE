using System.Net;
using System.Net.Http.Json;
using System.ServiceModel;
using System.Text.Json;
using Xunit;

namespace Gateway.Tests;

[Collection(PasserelleCollection.Nom)]
public class Ps7Tests(PasserelleFixture passerelle)
{
    [Fact]
    public async Task Job_IsCamelCaseJson_WithUtcDeadline()
    {
        var mission = await passerelle.Client("alice").GetFromJsonAsync<JsonElement>($"/api/ps7/jobs/{FauxPs7.JobConnu}");

        Assert.Equal(FauxPs7.JobConnu.ToString(), mission.GetProperty("id").GetString());
        Assert.Equal("ACCEPTED", mission.GetProperty("status").GetString());
        Assert.Equal("2026-11-18T12:41:00Z", mission.GetProperty("deadline").GetString());
        Assert.Equal("La Tavola", mission.GetProperty("request").GetProperty("pickup").GetProperty("name").GetString());
        Assert.Equal(48.8483, mission.GetProperty("request").GetProperty("dropoff").GetProperty("latitude").GetDouble());
        Assert.True(mission.TryGetProperty("followId", out _));
        Assert.True(mission.TryGetProperty("driverId", out _));
    }

    [Fact]
    public async Task TrackingAndDriver_AreTranslated()
    {
        var client = passerelle.Client("alice");

        var suivi = await client.GetFromJsonAsync<JsonElement>($"/api/ps7/tracking/{Guid.NewGuid()}");
        Assert.Equal("PICKED_UP", suivi.GetProperty("status").GetString());
        Assert.Equal(2.3481, suivi.GetProperty("position").GetProperty("longitude").GetDouble());

        var livreur = await client.GetFromJsonAsync<JsonElement>($"/api/ps7/drivers/{Guid.NewGuid()}");
        Assert.Equal("Tom", livreur.GetProperty("name").GetString());
    }

    [Theory]
    [InlineData("/api/ps7/jobs/pas-un-guid", HttpStatusCode.BadRequest)]
    [InlineData("/api/ps7/jobs/00000000-0000-4000-8000-000000000099", HttpStatusCode.NotFound)]
    public async Task Job_Errors_AreJson(string chemin, HttpStatusCode attendu)
    {
        var reponse = await passerelle.Client("alice").GetAsync(chemin);

        Assert.Equal(attendu, reponse.StatusCode);
        var erreur = await reponse.Content.ReadFromJsonAsync<ErreurApi>();
        Assert.Equal((int)attendu, erreur!.Status);
        Assert.False(string.IsNullOrWhiteSpace(erreur.Message));
    }

    [Fact]
    public async Task ServiceDownOrSlow_Gives502Or504()
    {
        var client = passerelle.Client("alice");
        try
        {
            passerelle.Ps7.Panne = new EndpointNotFoundException("pas de service");
            Assert.Equal(HttpStatusCode.BadGateway, (await client.GetAsync($"/api/ps7/jobs/{FauxPs7.JobConnu}")).StatusCode);

            passerelle.Ps7.Panne = new TimeoutException();
            Assert.Equal(HttpStatusCode.GatewayTimeout, (await client.GetAsync($"/api/ps7/jobs/{FauxPs7.JobConnu}")).StatusCode);
        }
        finally
        {
            passerelle.Ps7.Panne = null;
        }
    }

    [Fact]
    public async Task Quote_ThenAcceptance()
    {
        var client = passerelle.Client("alice");
        var demande = new
        {
            pickup = new { latitude = 48.8428, longitude = 2.3496, name = "La Tavola" },
            dropoff = new { latitude = 48.8483, longitude = 2.3448, name = "12 rue des Écoles" },
            itemCount = 2,
            urgency = "NORMAL",
        };

        var devis = await (await client.PostAsJsonAsync("/api/ps7/quotes", demande)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("00:25:00", devis.GetProperty("estimatedTime").GetString());
        Assert.Equal(7.45m, devis.GetProperty("price").GetDecimal());

        var acceptation = await client.PostAsync($"/api/ps7/quotes/{FauxPs7.QuoteConnu}/acceptance", null);
        Assert.Equal(HttpStatusCode.OK, acceptation.StatusCode);
        var mission = await acceptation.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("PENDING", mission.GetProperty("status").GetString());

        var dejaAcceptee = await client.PostAsync($"/api/ps7/quotes/{Guid.NewGuid()}/acceptance", null);
        Assert.Equal(HttpStatusCode.NotFound, dejaAcceptee.StatusCode);
    }

    [Fact]
    public async Task Quote_InvalidBody_Gives400()
    {
        var client = passerelle.Client("alice");

        var vide = await client.PostAsync("/api/ps7/quotes", new StringContent("pas du json", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, vide.StatusCode);

        var invalide = await client.PostAsJsonAsync("/api/ps7/quotes", new { itemCount = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, invalide.StatusCode);
        Assert.Contains("ItemCount", (await invalide.Content.ReadFromJsonAsync<ErreurApi>())!.Message);
    }

    [Fact]
    public async Task Cancellation_BeforePickup_CancelsTheJob()
    {
        var alice = passerelle.Client("alice");
        var jobId = await MissionPour(alice, FauxCoo.CommandeAlice);

        await alice.PostAsync($"/api/coo/orders/{FauxCoo.CommandeAlice}/cancellation", null);
        var annulation = await alice.PostAsync($"/api/ps7/jobs/{jobId}/cancellation", null);

        Assert.Equal(HttpStatusCode.OK, annulation.StatusCode);
        Assert.Equal("CANCELLED", (await annulation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        var encore = await alice.PostAsync($"/api/ps7/jobs/{jobId}/cancellation", null);
        Assert.Equal(HttpStatusCode.OK, encore.StatusCode);
    }

    [Fact]
    public async Task Cancellation_OfSomeoneElsesJob_IsForbidden()
    {
        var jobId = await MissionPour(passerelle.Client("alice"), FauxCoo.CommandeAlice);

        var bob = passerelle.Client("bob");
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.PostAsync($"/api/ps7/jobs/{jobId}/cancellation", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await bob.PostAsync($"/api/coo/orders/{FauxCoo.CommandeAlice}/cancellation", null)).StatusCode);
    }

    [Fact]
    public async Task Cancellation_AfterPickup_Gives409()
    {
        var alice = passerelle.Client("alice");
        var jobId = await MissionPour(alice, FauxCoo.CommandeAlice);
        passerelle.Ps7.Missions[Guid.Parse(jobId)].Status = Polyveroo.SharedLibrary.Models.Enums.JobStatus.PICKED_UP;
        await alice.PostAsync($"/api/coo/orders/{FauxCoo.CommandeAlice}/cancellation", null);

        var annulation = await alice.PostAsync($"/api/ps7/jobs/{jobId}/cancellation", null);

        Assert.Equal(HttpStatusCode.Conflict, annulation.StatusCode);
    }

    [Fact]
    public async Task Cancellation_WhileTheOrderIsNotCancelled_Gives409()
    {
        var alice = passerelle.Client("alice");
        var jobId = await MissionPour(alice, FauxCoo.CommandeAliceEnCours);

        var annulation = await alice.PostAsync($"/api/ps7/jobs/{jobId}/cancellation", null);

        Assert.Equal(HttpStatusCode.Conflict, annulation.StatusCode);
        Assert.Equal("PENDING", passerelle.Ps7.Missions[Guid.Parse(jobId)].Status.ToString());
    }

    [Fact]
    public async Task Quote_ForSomeoneElsesOrder_IsForbidden()
    {
        var reponse = await passerelle.Client("alice").PostAsJsonAsync("/api/ps7/quotes", new
        {
            pickup = new { latitude = 48.8428, longitude = 2.3496 },
            dropoff = new { latitude = 48.8483, longitude = 2.3448 },
            reference = FauxCoo.CommandeBob.ToString(),
        });

        Assert.Equal(HttpStatusCode.Forbidden, reponse.StatusCode);
    }

    [Fact]
    public async Task Route_IsGivenToTheOrderOwnerOnly()
    {
        var alice = passerelle.Client("alice");
        var jobId = await MissionPour(alice, FauxCoo.CommandeAliceEnCours);

        var trajet = await alice.GetFromJsonAsync<JsonElement>($"/api/ps7/jobs/{jobId}/route");
        var chemin = trajet.GetProperty("path").EnumerateArray().ToList();
        Assert.Equal(3, chemin.Count);
        // du restaurant au client, pas depuis le livreur
        Assert.Equal(48.8428, chemin[0].GetProperty("latitude").GetDouble());
        Assert.Equal(48.8483, chemin[^1].GetProperty("latitude").GetDouble());

        Assert.Equal(HttpStatusCode.Forbidden, (await passerelle.Client("bob").GetAsync($"/api/ps7/jobs/{jobId}/route")).StatusCode);
        // mission sans commande PolyMiam
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.GetAsync($"/api/ps7/jobs/{FauxPs7.JobConnu}/route")).StatusCode);
    }

    [Fact]
    public async Task OrderCancellation_IsForwardedToTheCoo()
    {
        var reponse = await passerelle.Client("alice").PostAsync($"/api/coo/orders/{FauxCoo.CommandeAlice}/cancellation", null);

        Assert.Equal(HttpStatusCode.OK, reponse.StatusCode);
        Assert.NotNull(passerelle.Coo.Derniere($"/api/orders/{FauxCoo.CommandeAlice}/cancellation"));
    }

    // devis avec la commande en référence, puis acceptation
    internal static async Task<string> MissionPour(HttpClient client, Guid orderId)
    {
        var devis = await client.PostAsJsonAsync("/api/ps7/quotes", new
        {
            pickup = new { latitude = 48.8428, longitude = 2.3496, name = "La Tavola" },
            dropoff = new { latitude = 48.8483, longitude = 2.3448, name = "12 rue des Écoles" },
            reference = orderId.ToString(),
        });
        Assert.Equal(HttpStatusCode.OK, devis.StatusCode);
        var acceptation = await client.PostAsync($"/api/ps7/quotes/{FauxPs7.QuoteConnu}/acceptance", null);
        return (await acceptation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }
}

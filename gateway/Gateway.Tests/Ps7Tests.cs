using System.Net;
using System.Net.Http.Json;
using System.ServiceModel;
using System.Text.Json;
using Polyveroo.SharedLibrary.Models.Enums;
using Xunit;

namespace Gateway.Tests;

// accès du COO à PS7 (service à service) et ce qui reste de PS7 côté navigateur
[Collection(PasserelleCollection.Nom)]
public class Ps7Tests(PasserelleFixture passerelle)
{
    private static object Demande(Guid commande) => new
    {
        pickup = new { latitude = 48.8428, longitude = 2.3496, name = "La Tavola" },
        dropoff = new { latitude = 48.8483, longitude = 2.3448, name = "12 rue des Écoles" },
        itemCount = 2,
        weight = 0.9,
        urgency = "NORMAL",
        reference = commande.ToString(),
        deliverAt = "2026-11-18T12:45:00Z",
    };

    [Fact]
    public async Task ServiceRoutes_WithoutToken_Give401()
    {
        var coo = passerelle.ServiceCoo(null);

        var devis = await coo.PostAsJsonAsync("/api/service/ps7/quotes", Demande(FauxCoo.CommandeAlice));
        var mission = await coo.GetAsync($"/api/service/ps7/jobs/{FauxPs7.JobConnu}");

        Assert.Equal(HttpStatusCode.Unauthorized, devis.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, mission.StatusCode);
        Assert.Equal("Jeton de service absent.", (await devis.Content.ReadFromJsonAsync<ErreurApi>())!.Message);
        Assert.Equal("Bearer", mission.Headers.WwwAuthenticate.ToString());
    }

    public static TheoryData<string, string> JetonsRefuses() => new()
    {
        { "pas un jwt", "n'importe quoi" },
        { "expiré", JetonsTest.Coo(expiration: DateTime.UtcNow.AddMinutes(-5)) },
        { "mauvaise audience", JetonsTest.Coo(audience: "account") },
        { "signé par une autre clé", JetonsTest.Coo(cle: JetonsTest.AutreCle) },
        { "autre émetteur", JetonsTest.Coo(emetteur: "http://keycloak.test/realms/autre") },
    };

    [Theory]
    [MemberData(nameof(JetonsRefuses))]
    public async Task ServiceRoutes_WithAnInvalidToken_Give401(string cas, string jeton)
    {
        var reponse = await passerelle.ServiceCoo(jeton).GetAsync($"/api/service/ps7/jobs/{FauxPs7.JobConnu}");

        Assert.True(reponse.StatusCode == HttpStatusCode.Unauthorized, cas);
        Assert.Equal("Jeton de service invalide ou expiré.", (await reponse.Content.ReadFromJsonAsync<ErreurApi>())!.Message);
    }

    [Fact]
    public async Task ServiceRoutes_WithoutThePs7ClientRole_Give403()
    {
        var reponse = await passerelle.ServiceCoo(JetonsTest.Coo(roles: ["offline_access"]))
            .GetAsync($"/api/service/ps7/jobs/{FauxPs7.JobConnu}");

        Assert.Equal(HttpStatusCode.Forbidden, reponse.StatusCode);
    }

    [Fact]
    public async Task BrowserSession_IsNotEnoughForServiceRoutes()
    {
        var reponse = await passerelle.Client("alice").GetAsync($"/api/service/ps7/jobs/{FauxPs7.JobConnu}");

        Assert.Equal(HttpStatusCode.Unauthorized, reponse.StatusCode);
    }

    [Theory]
    [InlineData("POST", "/api/ps7/quotes")]
    [InlineData("POST", "/api/ps7/quotes/a2b4c6d8-0000-4000-8000-000000000002/acceptance")]
    [InlineData("POST", "/api/ps7/jobs/6f1c2a3b-0000-4000-8000-000000000001/cancellation")]
    [InlineData("GET", "/api/ps7/jobs/6f1c2a3b-0000-4000-8000-000000000001")]
    [InlineData("GET", "/api/ps7/tracking/6f1c2a3b-0000-4000-8000-000000000001")]
    public async Task Browser_CannotDriveDeliveriesAnymore(string methode, string chemin)
    {
        var reponse = await passerelle.Client("alice").SendAsync(new HttpRequestMessage(new HttpMethod(methode), chemin));

        Assert.Equal(HttpStatusCode.NotFound, reponse.StatusCode);
    }

    [Fact]
    public async Task Coo_QuotesThenAccepts_WithItsReferenceAndPromisedTime()
    {
        var coo = passerelle.ServiceCoo();

        var devis = await coo.PostAsJsonAsync("/api/service/ps7/quotes", Demande(FauxCoo.CommandeAlice));
        Assert.Equal(HttpStatusCode.OK, devis.StatusCode);
        var quote = await devis.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(7.45m, quote.GetProperty("price").GetDecimal());
        Assert.Equal("00:25:00", quote.GetProperty("estimatedTime").GetString());
        Assert.Equal("2026-11-18T12:31:00Z", quote.GetProperty("expiresAt").GetString());
        // ce que PS7 a reçu : la commande et l'heure promise du COO
        Assert.Equal(FauxCoo.CommandeAlice.ToString(), passerelle.Ps7.DernierDevis!.Reference);
        Assert.Equal(new DateTime(2026, 11, 18, 12, 45, 0, DateTimeKind.Utc), passerelle.Ps7.DernierDevis.DeliverAt);

        var acceptation = await coo.PostAsync($"/api/service/ps7/quotes/{FauxPs7.QuoteConnu}/acceptance", null);
        Assert.Equal(HttpStatusCode.OK, acceptation.StatusCode);
        var mission = await acceptation.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("PENDING", mission.GetProperty("status").GetString());
        Assert.Equal(FauxCoo.CommandeAlice.ToString(), mission.GetProperty("request").GetProperty("reference").GetString());

        var inconnu = await coo.PostAsync($"/api/service/ps7/quotes/{Guid.NewGuid()}/acceptance", null);
        Assert.Equal(HttpStatusCode.NotFound, inconnu.StatusCode);
    }

    [Fact]
    public async Task Coo_ReadsJobAndTracking_WithUtcTimes()
    {
        var coo = passerelle.ServiceCoo();

        var mission = await coo.GetFromJsonAsync<JsonElement>($"/api/service/ps7/jobs/{FauxPs7.JobConnu}");
        Assert.Equal("ACCEPTED", mission.GetProperty("status").GetString());
        Assert.Equal("2026-11-18T12:41:00Z", mission.GetProperty("deadline").GetString());
        var followId = mission.GetProperty("followId").GetString();

        var suivi = await coo.GetFromJsonAsync<JsonElement>($"/api/service/ps7/tracking/{followId}");
        Assert.Equal("PICKED_UP", suivi.GetProperty("status").GetString());
        Assert.Equal("Tom", suivi.GetProperty("driverName").GetString());
        Assert.Equal(2.3481, suivi.GetProperty("position").GetProperty("longitude").GetDouble());
    }

    [Theory]
    [InlineData("/api/service/ps7/jobs/pas-un-guid", HttpStatusCode.BadRequest)]
    [InlineData("/api/service/ps7/jobs/00000000-0000-4000-8000-000000000099", HttpStatusCode.NotFound)]
    public async Task Job_Errors_AreJson(string chemin, HttpStatusCode attendu)
    {
        var reponse = await passerelle.ServiceCoo().GetAsync(chemin);

        Assert.Equal(attendu, reponse.StatusCode);
        var erreur = await reponse.Content.ReadFromJsonAsync<ErreurApi>();
        Assert.Equal((int)attendu, erreur!.Status);
        Assert.False(string.IsNullOrWhiteSpace(erreur.Message));
    }

    [Fact]
    public async Task Ps7DownOrSlow_Gives502Or504()
    {
        var coo = passerelle.ServiceCoo();
        try
        {
            passerelle.Ps7.Panne = new EndpointNotFoundException("pas de service");
            Assert.Equal(HttpStatusCode.BadGateway, (await coo.GetAsync($"/api/service/ps7/jobs/{FauxPs7.JobConnu}")).StatusCode);

            passerelle.Ps7.Panne = new TimeoutException();
            Assert.Equal(HttpStatusCode.GatewayTimeout, (await coo.GetAsync($"/api/service/ps7/jobs/{FauxPs7.JobConnu}")).StatusCode);
        }
        finally
        {
            passerelle.Ps7.Panne = null;
        }
    }

    [Fact]
    public async Task Quote_InvalidBody_Gives400()
    {
        var coo = passerelle.ServiceCoo();

        var vide = await coo.PostAsync("/api/service/ps7/quotes",
            new StringContent("pas du json", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, vide.StatusCode);

        var invalide = await coo.PostAsJsonAsync("/api/service/ps7/quotes", new { itemCount = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, invalide.StatusCode);
        Assert.Contains("ItemCount", (await invalide.Content.ReadFromJsonAsync<ErreurApi>())!.Message);
    }

    [Fact]
    public async Task Coo_CancelsTheJob_UntilItIsPickedUp()
    {
        var coo = passerelle.ServiceCoo();
        var annulable = await MissionPour(FauxCoo.CommandeAlice);
        var recuperee = await MissionPour(FauxCoo.CommandeAlice);
        passerelle.Ps7.Missions[recuperee].Status = JobStatus.PICKED_UP;

        var annulation = await coo.PostAsync($"/api/service/ps7/jobs/{annulable}/cancellation", null);
        var encore = await coo.PostAsync($"/api/service/ps7/jobs/{annulable}/cancellation", null);
        var trop = await coo.PostAsync($"/api/service/ps7/jobs/{recuperee}/cancellation", null);

        Assert.Equal("CANCELLED", (await annulation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK, encore.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, trop.StatusCode);
        Assert.Equal(JobStatus.PICKED_UP, passerelle.Ps7.Missions[recuperee].Status);
    }

    [Fact]
    public async Task ServiceCall_IsTracedAsComingFromTheCoo()
    {
        await passerelle.ServiceCoo().GetAsync($"/api/service/ps7/jobs/{FauxPs7.JobConnu}");

        Assert.Contains(passerelle.Factory.Journal.Lignes, ligne =>
            ligne.StartsWith($"TRACE coo (service) -> passerelle (GET /api/service/ps7/jobs/{FauxPs7.JobConnu})"));
    }

    [Fact]
    public async Task Route_IsGivenToTheOrderOwnerOnly()
    {
        var alice = passerelle.Client("alice");
        var jobId = await MissionPour(FauxCoo.CommandeAliceEnCours);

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

    // mission créée comme le fait le COO : devis avec la commande en référence, puis acceptation
    private Task<Guid> MissionPour(Guid orderId) => MissionPour(passerelle, orderId);

    internal static async Task<Guid> MissionPour(PasserelleFixture passerelle, Guid orderId)
    {
        var coo = passerelle.ServiceCoo();
        var devis = await coo.PostAsJsonAsync("/api/service/ps7/quotes", Demande(orderId));
        Assert.Equal(HttpStatusCode.OK, devis.StatusCode);
        var acceptation = await coo.PostAsync($"/api/service/ps7/quotes/{FauxPs7.QuoteConnu}/acceptance", null);
        return Guid.Parse((await acceptation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!);
    }
}

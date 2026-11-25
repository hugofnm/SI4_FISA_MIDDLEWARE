using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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
    public async Task FullDelivery_EventsAreSentToTheCoo()
    {
        // alice demande un devis pour sa commande et l'accepte
        var jobId = await Ps7Tests.MissionPour(passerelle.Client("alice"), FauxCoo.CommandeAlice);

        var leo = Livreur();
        var attente = await leo.GetFromJsonAsync<JsonElement>("/api/ps7/driver/jobs/pending");
        Assert.Contains(attente.EnumerateArray(), j => j.GetProperty("id").GetString() == jobId);

        var prise = await leo.PostAsync($"/api/ps7/driver/jobs/{jobId}/acceptance", null);
        Assert.Equal(HttpStatusCode.OK, prise.StatusCode);
        var followId = Guid.Parse((await prise.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("followId").GetString()!);

        // un autre livreur ne touche pas à la livraison de leo
        var autre = await Livreur("ines").PostAsync($"/api/ps7/driver/tracking/{followId}/pickup", null);
        Assert.Equal(HttpStatusCode.Forbidden, autre.StatusCode);

        await leo.PostAsync($"/api/ps7/driver/tracking/{followId}/pickup", null);
        var livraison = await leo.PostAsync($"/api/ps7/driver/tracking/{followId}/delivery", null);
        Assert.Equal("DELIVERED", (await livraison.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        // les événements que PS7 publie sur ActiveMQ, comme les reçoit SuiviLivraisons
        var suivi = Suivi();
        Assert.True(await suivi.TraiterAsync("JobAccepted",
            JsonSerializer.Serialize(new { JobId = Guid.Parse(jobId), DriverId = Guid.NewGuid(), FollowId = followId })));
        Assert.True(await suivi.TraiterAsync("PositionUpdated", JsonSerializer.Serialize(new { FollowId = followId })));
        Assert.True(await suivi.TraiterAsync("DeliveryPickedUp", JsonSerializer.Serialize(new { FollowId = followId })));
        Assert.True(await suivi.TraiterAsync("DeliveryCompleted", JsonSerializer.Serialize(new { FollowId = followId })));

        Assert.Equal(["ASSIGNED", "AT_PICKUP", "PICKED_UP", "IN_TRANSIT", "ARRIVED", "DELIVERED"], StatutsCoo(FauxCoo.CommandeAlice).TakeLast(6));
    }

    [Fact]
    public async Task Failure_SendsFailedToTheCoo_BeforeEndingTheJob()
    {
        var jobId = await Ps7Tests.MissionPour(passerelle.Client("bob"), FauxCoo.CommandeBob);
        var leo = Livreur();
        var prise = await leo.PostAsync($"/api/ps7/driver/jobs/{jobId}/acceptance", null);
        var followId = (await prise.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("followId").GetString();

        var echec = await leo.PostAsync($"/api/ps7/driver/tracking/{followId}/failure", null);

        Assert.Equal(HttpStatusCode.OK, echec.StatusCode);
        Assert.Equal("FAILED", StatutsCoo(FauxCoo.CommandeBob).Last());
    }

    [Fact]
    public async Task Event_ForAJobWithoutOrder_IsIgnored()
    {
        // mission de JobConnu : pas de référence
        var avant = passerelle.Coo.Requetes.Count;

        Assert.True(await Suivi().TraiterAsync("JobAccepted",
            JsonSerializer.Serialize(new { JobId = FauxPs7.JobConnu, DriverId = Guid.NewGuid(), FollowId = Guid.NewGuid() })));
        Assert.Equal(avant, passerelle.Coo.Requetes.Count);
    }

    [Fact]
    public async Task AutoDriver_AcceptsAndDeliversTheJob()
    {
        var jobId = Guid.Parse(await Ps7Tests.MissionPour(passerelle.Client("alice"), FauxCoo.CommandeAliceEnCours));
        var mission = passerelle.Ps7.Missions[jobId];

        Assert.True(await Auto().LivrerAsync(mission, CancellationToken.None));

        Assert.Equal(Polyveroo.SharedLibrary.Models.Enums.JobStatus.DELIVERED, mission.Status);
        var livreur = passerelle.Ps7.Livreurs[mission.DriverId!.Value];
        Assert.StartsWith(LivreurAuto.Nom, livreur.Name);
        // il a roulé jusqu'au client
        Assert.Equal(mission.Request.Dropoff.Latitude, livreur.Position.Latitude);
    }

    [Fact]
    public async Task AutoDriver_SkipsAJobTakenByARealDriver()
    {
        var jobId = await Ps7Tests.MissionPour(passerelle.Client("alice"), FauxCoo.CommandeAliceEnCours);
        await Livreur().PostAsync($"/api/ps7/driver/jobs/{jobId}/acceptance", null);

        Assert.False(await Auto().LivrerAsync(passerelle.Ps7.Missions[Guid.Parse(jobId)], CancellationToken.None));
    }

    private LivreurAuto Auto() =>
        passerelle.Factory.Services.GetServices<IHostedService>().OfType<LivreurAuto>().Single();

    private SuiviLivraisons Suivi() =>
        passerelle.Factory.Services.GetServices<IHostedService>().OfType<SuiviLivraisons>().Single();

    private List<string?> StatutsCoo(Guid orderId) => passerelle.Coo.Requetes
        .Where(r => r.CheminEtQuery == $"/api/deliveries/{orderId}/status")
        .Select(r => JsonDocument.Parse(r.Corps).RootElement.GetProperty("status").GetString())
        .ToList();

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

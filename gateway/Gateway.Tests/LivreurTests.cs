using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Polyveroo.SharedLibrary.Models.Enums;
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
    public async Task FullDelivery_StaysInPs7_WithoutCallingTheCoo()
    {
        var jobId = await Ps7Tests.MissionPour(passerelle, FauxCoo.CommandeAlice);
        var avant = passerelle.Coo.Requetes.Count;

        var leo = Livreur();
        var attente = await leo.GetFromJsonAsync<JsonElement>("/api/ps7/driver/jobs/pending");
        Assert.Contains(attente.EnumerateArray(), j => j.GetProperty("id").GetString() == jobId.ToString());

        var prise = await leo.PostAsync($"/api/ps7/driver/jobs/{jobId}/acceptance", null);
        Assert.Equal(HttpStatusCode.OK, prise.StatusCode);
        var followId = Guid.Parse((await prise.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("followId").GetString()!);

        // un autre livreur ne touche pas à la livraison de leo
        var autre = await Livreur("ines").PostAsync($"/api/ps7/driver/tracking/{followId}/pickup", null);
        Assert.Equal(HttpStatusCode.Forbidden, autre.StatusCode);

        await leo.PostAsync($"/api/ps7/driver/tracking/{followId}/pickup", null);
        var livraison = await leo.PostAsync($"/api/ps7/driver/tracking/{followId}/delivery", null);
        Assert.Equal("DELIVERED", (await livraison.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        // aucun callback de livraison : le COO relit lui-même PS7
        Assert.DoesNotContain(passerelle.Coo.Requetes.Skip(avant), r => r.CheminEtQuery.Contains("deliver"));
    }

    [Fact]
    public async Task Failure_IsAFailureInPs7_WithItsReason_AndNoCooCall()
    {
        var jobId = await Ps7Tests.MissionPour(passerelle, FauxCoo.CommandeBob);
        var leo = Livreur();
        var prise = await leo.PostAsync($"/api/ps7/driver/jobs/{jobId}/acceptance", null);
        var followId = (await prise.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("followId").GetString();
        var avant = passerelle.Coo.Requetes.Count;

        var echec = await leo.PostAsJsonAsync($"/api/ps7/driver/tracking/{followId}/failure", new { reason = "CUSTOMER_UNAVAILABLE" });

        Assert.Equal(HttpStatusCode.OK, echec.StatusCode);
        var mission = await echec.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("FAILED", mission.GetProperty("status").GetString());
        Assert.Equal("CUSTOMER_UNAVAILABLE", mission.GetProperty("failureReason").GetString());
        Assert.Equal(JobStatus.FAILED, passerelle.Ps7.Missions[jobId].Status);
        Assert.Equal(avant, passerelle.Coo.Requetes.Count);
    }

    [Fact]
    public async Task Failure_WithoutAValidReason_Gives400()
    {
        var jobId = await Ps7Tests.MissionPour(passerelle, FauxCoo.CommandeBob);
        var leo = Livreur();
        var prise = await leo.PostAsync($"/api/ps7/driver/jobs/{jobId}/acceptance", null);
        var followId = (await prise.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("followId").GetString();

        var echec = await leo.PostAsJsonAsync($"/api/ps7/driver/tracking/{followId}/failure", new { reason = "PLUIE" });

        Assert.Equal(HttpStatusCode.BadRequest, echec.StatusCode);
        Assert.Equal(JobStatus.ACCEPTED, passerelle.Ps7.Missions[jobId].Status);
    }

    [Fact]
    public async Task AutoDriver_AcceptsAndDeliversTheJob()
    {
        var jobId = await Ps7Tests.MissionPour(passerelle, FauxCoo.CommandeAliceEnCours);
        var mission = passerelle.Ps7.Missions[jobId];

        Assert.True(await Auto().LivrerAsync(mission, CancellationToken.None));

        Assert.Equal(JobStatus.DELIVERED, mission.Status);
        var livreur = passerelle.Ps7.Livreurs[mission.DriverId!.Value];
        Assert.StartsWith(LivreurAuto.Nom, livreur.Name);
        // il a roulé jusqu'au client
        Assert.Equal(mission.Request.Dropoff.Latitude, livreur.Position.Latitude);
    }

    [Fact]
    public async Task AutoDriver_SkipsAJobTakenByARealDriver()
    {
        var jobId = await Ps7Tests.MissionPour(passerelle, FauxCoo.CommandeAliceEnCours);
        await Livreur().PostAsync($"/api/ps7/driver/jobs/{jobId}/acceptance", null);

        Assert.False(await Auto().LivrerAsync(passerelle.Ps7.Missions[jobId], CancellationToken.None));
    }

    [Fact]
    public void AutoDriver_IsOnlineBeforeTheFirstQuote()
    {
        var livreur = Auto().MettreEnLigne();

        Assert.StartsWith(LivreurAuto.Nom, livreur.Name);
        Assert.NotEqual(DriverStatus.OFFLINE, livreur.Status);
        Assert.Empty(livreur.Position.Validate());
        // déjà en ligne : pas un 2e livreur
        Assert.Equal(livreur.Id, Auto().MettreEnLigne().Id);
    }

    private LivreurAuto Auto() =>
        passerelle.Factory.Services.GetServices<IHostedService>().OfType<LivreurAuto>().Single();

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

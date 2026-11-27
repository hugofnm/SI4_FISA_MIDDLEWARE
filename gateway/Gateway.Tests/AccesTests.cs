using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Gateway.Tests;

[Collection(PasserelleCollection.Nom)]
public class AccesTests(PasserelleFixture passerelle)
{
    [Theory]
    [InlineData("/api/me")]
    [InlineData("/api/coo/users")]
    [InlineData("/api/coo/admin/alerts")]
    [InlineData("/api/ps7/jobs/6f1c2a3b-0000-4000-8000-000000000001/route")]
    public async Task ProtectedRoutes_WithoutSession_Give401Json_NotARedirect(string chemin)
    {
        var reponse = await passerelle.Client().GetAsync(chemin);

        Assert.Equal(HttpStatusCode.Unauthorized, reponse.StatusCode);
        var erreur = await reponse.Content.ReadFromJsonAsync<ErreurApi>();
        Assert.Equal("Connectez-vous pour continuer.", erreur!.Message);
    }

    [Fact]
    public async Task OwnOrders_AreRelayed_WithVerifiedIdentityHeaders()
    {
        var client = passerelle.Client("alice");
        client.DefaultRequestHeaders.Add("X-User-Id", FauxCoo.Bob.ToString());
        client.DefaultRequestHeaders.Add("Cookie", "polymiam.session=xyz");

        var reponse = await client.GetAsync($"/api/coo/users/{FauxCoo.Alice}/orders");

        Assert.Equal(HttpStatusCode.OK, reponse.StatusCode);
        var recue = passerelle.Coo.Derniere($"/api/users/{FauxCoo.Alice}/orders");
        Assert.NotNull(recue);
        Assert.Equal(FauxCoo.Alice.ToString(), recue.EnTetes["X-User-Id"]);
        Assert.Equal("alice", recue.EnTetes["X-User-Name"]);
        Assert.False(recue.EnTetes.ContainsKey("Cookie"));
    }

    [Fact]
    public async Task OrdersOfSomeoneElse_Give403()
    {
        var reponse = await passerelle.Client("alice").GetAsync($"/api/coo/users/{FauxCoo.Bob}/orders");

        Assert.Equal(HttpStatusCode.Forbidden, reponse.StatusCode);
        Assert.Null(passerelle.Coo.Derniere($"/api/users/{FauxCoo.Bob}/orders"));
    }

    [Fact]
    public async Task OrderRoutes_CheckTheOwner()
    {
        var alice = passerelle.Client("alice");

        Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync($"/api/coo/orders/{FauxCoo.CommandeAlice}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await alice.PostAsync($"/api/coo/orders/{FauxCoo.CommandeAlice}/payment", null)).StatusCode);

        var autre = await alice.PostAsync($"/api/coo/orders/{FauxCoo.CommandeBob}/payment", null);
        Assert.Equal(HttpStatusCode.Forbidden, autre.StatusCode);
        Assert.Null(passerelle.Coo.Derniere($"/api/orders/{FauxCoo.CommandeBob}/payment"));

        var inconnue = await alice.GetAsync($"/api/coo/orders/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, inconnue.StatusCode);
        Assert.Equal("commande inconnue", (await inconnue.Content.ReadFromJsonAsync<ErreurApi>())!.Message);
    }

    [Theory]
    [InlineData("POST", "/delivery-quote")]
    [InlineData("GET", "/suggestions")]
    public async Task QuoteAndSuggestions_AreRelayedToTheOwnerOnly(string methode, string suite)
    {
        var alice = passerelle.Client("alice");

        var sienne = await alice.SendAsync(new HttpRequestMessage(new HttpMethod(methode), $"/api/coo/orders/{FauxCoo.CommandeAlice}{suite}"));
        var autre = await alice.SendAsync(new HttpRequestMessage(new HttpMethod(methode), $"/api/coo/orders/{FauxCoo.CommandeBob}{suite}"));

        Assert.Equal(HttpStatusCode.OK, sienne.StatusCode);
        Assert.NotNull(passerelle.Coo.Derniere($"/api/orders/{FauxCoo.CommandeAlice}{suite}"));
        Assert.Equal(HttpStatusCode.Forbidden, autre.StatusCode);
        Assert.Null(passerelle.Coo.Derniere($"/api/orders/{FauxCoo.CommandeBob}{suite}"));
    }

    [Fact]
    public async Task OrderCreation_UsesTheSessionUser()
    {
        var alice = passerelle.Client("alice");

        var reponse = await alice.PostAsJsonAsync("/api/coo/orders", new { restaurantId = "la-tavola" });

        Assert.Equal(HttpStatusCode.Created, reponse.StatusCode);
        var corps = await reponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(FauxCoo.Alice.ToString(), corps.GetProperty("userId").GetString());
        Assert.Equal("la-tavola", corps.GetProperty("restaurantId").GetString());
    }

    [Fact]
    public async Task OrderCreation_ForSomeoneElse_Gives403()
    {
        var reponse = await passerelle.Client("alice")
            .PostAsJsonAsync("/api/coo/orders", new { userId = FauxCoo.Bob, restaurantId = "la-tavola" });

        Assert.Equal(HttpStatusCode.Forbidden, reponse.StatusCode);
    }

    [Theory]
    [InlineData("/api/coo/admin/alerts")]
    [InlineData("/api/coo/admin/monitoring/statistics")]
    public async Task AdminRoutes_NeedTheAdminRole(string chemin)
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await passerelle.Client("alice").GetAsync(chemin)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await passerelle.Client("alice", "admin").GetAsync(chemin)).StatusCode);
    }

    [Fact]
    public async Task Schedules_OnlyForTheRestaurantManager()
    {
        var chemin = "/api/coo/restaurants/la-tavola/schedules/2026-11-18";

        Assert.Equal(HttpStatusCode.Forbidden, (await passerelle.Client("alice").GetAsync(chemin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await passerelle.Client("resto", "restaurateur", "sora-sushi").GetAsync(chemin)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await passerelle.Client("resto", "restaurateur", "la-tavola").GetAsync(chemin)).StatusCode);
    }

    [Fact]
    public async Task RestaurantCreation_OnlyForAdmins()
    {
        var restaurant = new { name = "Crêpes du campus", pickupLocation = "Hall B" };

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await passerelle.Client().PostAsJsonAsync("/api/coo/restaurants", restaurant)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await passerelle.Client("alice").PostAsJsonAsync("/api/coo/restaurants", restaurant)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await passerelle.Client("resto", "restaurateur", "la-tavola").PostAsJsonAsync("/api/coo/restaurants", restaurant)).StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await passerelle.Client("alice", "admin").PostAsJsonAsync("/api/coo/restaurants", restaurant)).StatusCode);
    }

    [Fact]
    public async Task DishCreation_OnlyForTheRestaurantManager()
    {
        var chemin = "/api/coo/restaurants/la-tavola/dishes";
        var plat = new { name = "Rigatoni", description = "Rigatoni arrabbiata", price = 12.5, category = "PLAT_CHAUD" };

        Assert.Equal(HttpStatusCode.Unauthorized, (await passerelle.Client().PostAsJsonAsync(chemin, plat)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await passerelle.Client("alice").PostAsJsonAsync(chemin, plat)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await passerelle.Client("resto", "restaurateur", "sora-sushi").PostAsJsonAsync(chemin, plat)).StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await passerelle.Client("resto", "restaurateur", "la-tavola").PostAsJsonAsync(chemin, plat)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await passerelle.Client("alice", "admin").PostAsJsonAsync(chemin, plat)).StatusCode);
    }

    [Fact]
    public async Task Me_ReturnsTheCooAccount_AndCreatesItWhenMissing()
    {
        var alice = await passerelle.Client("alice").GetFromJsonAsync<JsonElement>("/api/me");
        Assert.Equal(FauxCoo.Alice.ToString(), alice.GetProperty("id").GetString());
        Assert.Equal("STUDENT", alice.GetProperty("campusStatus").GetString());

        var dave = await passerelle.Client("dave").GetFromJsonAsync<JsonElement>("/api/me");
        Assert.Equal("dave", dave.GetProperty("username").GetString());
        Assert.Equal("NONE", dave.GetProperty("campusStatus").GetString());
        Assert.NotNull(passerelle.Coo.Requetes.LastOrDefault(r => r.Methode == "POST" && r.CheminEtQuery == "/api/users"));
    }

    [Fact]
    public async Task ChangingRequest_FromAnotherOrigin_Gives403()
    {
        var client = passerelle.Client("alice");
        client.DefaultRequestHeaders.Add("Origin", "https://evil.example");

        var reponse = await client.PostAsJsonAsync("/api/coo/orders", new { restaurantId = "la-tavola" });

        Assert.Equal(HttpStatusCode.Forbidden, reponse.StatusCode);
    }

    [Fact]
    public async Task Login_RedirectsToKeycloak_WithPkce()
    {
        var reponse = await passerelle.Client().GetAsync("/auth/login?returnUrl=/pages/commandes/");

        Assert.Equal(HttpStatusCode.Redirect, reponse.StatusCode);
        var adresse = reponse.Headers.Location!.ToString();
        Assert.StartsWith("http://keycloak.test/realms/polymiam/protocol/openid-connect/auth", adresse);
        Assert.Contains("client_id=polymiam-gateway", adresse);
        Assert.Contains("code_challenge_method=S256", adresse);
    }

    [Fact]
    public async Task Register_AsksKeycloakForTheSignUpForm()
    {
        var reponse = await passerelle.Client().GetAsync("/auth/register?returnUrl=/pages/commandes/");

        Assert.Equal(HttpStatusCode.Redirect, reponse.StatusCode);
        Assert.Contains("prompt=create", reponse.Headers.Location!.ToString());
    }

    [Fact]
    public async Task AccountPage_IsTheKeycloakAccountConsole()
    {
        var reponse = await passerelle.Client("alice").GetAsync("/auth/compte");

        Assert.Equal(HttpStatusCode.Redirect, reponse.StatusCode);
        Assert.Equal("http://keycloak.test/realms/polymiam/account", reponse.Headers.Location!.ToString());
    }

    [Theory]
    [InlineData("/pages/commandes/", "/pages/commandes/")]
    [InlineData("https://evil.example/", "/")]
    [InlineData("//evil.example", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData(null, "/")]
    public void ReturnUrl_StaysOnTheSite(string? demande, string attendu)
    {
        Assert.Equal(attendu, Authentification.CheminLocal(demande));
    }
}

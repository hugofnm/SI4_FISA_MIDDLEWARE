using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace Gateway.Tests;

// en-têtes de sécurité, taille des corps et validation des paramètres
[Collection(PasserelleCollection.Nom)]
public class SecuriteTests(PasserelleFixture passerelle)
{
    [Theory]
    [InlineData("/")]
    [InlineData("/api/me")]
    public async Task EveryResponse_HasSecurityHeaders(string chemin)
    {
        var reponse = await passerelle.Client("alice").GetAsync(chemin);

        Assert.Equal("nosniff", reponse.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", reponse.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("strict-origin-when-cross-origin", reponse.Headers.GetValues("Referrer-Policy").Single());
        var csp = reponse.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("default-src 'self'", csp);
        Assert.Contains("connect-src 'self'", csp);
        Assert.Contains("frame-ancestors 'none'", csp);
        Assert.Contains("form-action 'self' http://keycloak.test", csp);
        Assert.DoesNotContain("unsafe-inline", csp);
    }

    [Fact]
    public async Task ApiResponses_AreNeverCached()
    {
        var reponse = await passerelle.Client("alice").GetAsync("/api/me");

        Assert.True(reponse.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task TooLargeBody_Gives413()
    {
        var corps = new StringContent($"{{\"restaurantId\":\"{new string('x', 70 * 1024)}\"}}", System.Text.Encoding.UTF8, "application/json");

        var reponse = await passerelle.Client("alice").PostAsync("/api/coo/orders", corps);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, reponse.StatusCode);
        Assert.DoesNotContain(passerelle.Coo.Requetes, requete => requete.Corps.Length > 70 * 1024);
    }

    [Theory]
    [InlineData(91, 2.35)]
    [InlineData(-91, 2.35)]
    [InlineData(48.8, 181)]
    [InlineData(48.8, -180.5)]
    public async Task DriverPosition_OutOfRange_Gives400(double latitude, double longitude)
    {
        var leo = passerelle.Client("leo", "livreur");

        var position = await leo.PutAsJsonAsync("/api/ps7/driver/me/position", new { latitude, longitude });
        var suivi = await leo.PostAsJsonAsync($"/api/ps7/driver/tracking/{Guid.NewGuid()}/position", new { latitude, longitude });

        Assert.Equal(HttpStatusCode.BadRequest, position.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, suivi.StatusCode);
        Assert.Contains("comprise entre", (await position.Content.ReadFromJsonAsync<ErreurApi>())!.Message);
    }

    [Fact]
    public async Task DriverPosition_WithTooLongName_Gives400()
    {
        var reponse = await passerelle.Client("leo", "livreur").PutAsJsonAsync("/api/ps7/driver/me/position",
            new { latitude = 48.8, longitude = 2.35, name = new string('a', 500) });

        Assert.Equal(HttpStatusCode.BadRequest, reponse.StatusCode);
    }

    [Fact]
    public async Task UnknownEnumValues_Give400()
    {
        var leo = passerelle.Client("leo", "livreur");

        var statut = await leo.PutAsJsonAsync("/api/ps7/driver/me/status", new { status = 42 });
        var motif = await leo.PostAsJsonAsync($"/api/ps7/driver/tracking/{Guid.NewGuid()}/failure", new { reason = 42 });
        var texte = await leo.PutAsJsonAsync("/api/ps7/driver/me/status", new { status = "EN_VACANCES" });

        Assert.Equal(HttpStatusCode.BadRequest, statut.StatusCode);
        Assert.Contains("AVAILABLE", (await statut.Content.ReadFromJsonAsync<ErreurApi>())!.Message);
        Assert.Equal(HttpStatusCode.BadRequest, motif.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, texte.StatusCode);
    }
}

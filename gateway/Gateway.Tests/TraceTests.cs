using System.Net;
using Xunit;

namespace Gateway.Tests;

[Collection(PasserelleCollection.Nom)]
public class TraceTests(PasserelleFixture passerelle)
{
    [Fact]
    public async Task ApiCall_IsTracedFromFrontPageToCoo()
    {
        var client = passerelle.Client("alice");
        client.DefaultRequestHeaders.Referrer = new Uri("http://localhost/pages/accueil/");

        var reponse = await client.GetAsync("/api/coo/restaurants?q=pizza");

        Assert.Equal(HttpStatusCode.OK, reponse.StatusCode);
        Assert.Contains(passerelle.Factory.Journal.Lignes, ligne =>
            ligne.StartsWith("TRACE front (/pages/accueil/) -> passerelle (GET /api/coo/restaurants?q=pizza) -> ")
            && ligne.Contains("coo (GET /api/restaurants)")
            && ligne.Contains("=> 200"));
    }

    [Fact]
    public async Task StaticFiles_AreNotTraced()
    {
        var avant = passerelle.Factory.Journal.Lignes.Count;

        await passerelle.Client().GetAsync("/");

        Assert.DoesNotContain(passerelle.Factory.Journal.Lignes.Skip(avant), ligne => ligne.Contains("passerelle (GET /)"));
    }
}

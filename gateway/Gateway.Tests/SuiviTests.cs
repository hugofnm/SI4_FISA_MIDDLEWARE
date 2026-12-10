using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Polyveroo.SharedLibrary.Events;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;
using Xunit;

namespace Gateway.Tests;

// suivi en direct par la passerelle (SSE) : le navigateur ne parle plus au broker
[Collection(PasserelleCollection.Nom)]
public class SuiviTests(PasserelleFixture passerelle)
{
    private static readonly Guid Suivi = FauxCoo.SuiviAliceEnCours;
    private static string Chemin(Guid commande) => $"/api/suivi/{commande}";

    private static object Position(double latitude) => new PositionUpdated
    {
        FollowId = Suivi,
        Position = new Position(latitude, 2.3481, null),
    };

    // lit les événements SSE (nom + données) jusqu'à en avoir `nombre`, ou la fin du flux
    private static async Task<List<(string Nom, JsonElement Donnees)>> LireAsync(StreamReader flux, int nombre)
    {
        var evenements = new List<(string, JsonElement)>();
        string? nom = null;
        using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (evenements.Count < nombre)
        {
            var ligne = await flux.ReadLineAsync(delai.Token);
            if (ligne is null)
                break;
            if (ligne.StartsWith("event: ", StringComparison.Ordinal))
                nom = ligne["event: ".Length..];
            else if (ligne.StartsWith("data: ", StringComparison.Ordinal) && nom is not null)
            {
                evenements.Add((nom, JsonSerializer.Deserialize<JsonElement>(ligne["data: ".Length..])));
                nom = null;
            }
        }
        return evenements;
    }

    private async Task<HttpResponseMessage> OuvrirAsync(HttpClient client, Guid commande) =>
        await client.GetAsync(Chemin(commande), HttpCompletionOption.ResponseHeadersRead);

    [Fact]
    public async Task Owner_ReceivesFilteredEvents_UntilDelivery()
    {
        using var reponse = await OuvrirAsync(passerelle.Client("alice"), FauxCoo.CommandeAliceEnCours);
        Assert.Equal(HttpStatusCode.OK, reponse.StatusCode);
        Assert.Equal("text/event-stream", reponse.Content.Headers.ContentType?.MediaType);
        using var flux = new StreamReader(await reponse.Content.ReadAsStreamAsync());

        Assert.Equal("pret", (await LireAsync(flux, 1))[0].Nom);

        var broker = passerelle.Factory.Broker;
        // le livreur va au restaurant : le client ne doit pas voir où il est
        await broker.PublierAsync(Suivi, nameof(PositionUpdated), Position(48.80));
        await broker.PublierAsync(Suivi, nameof(DeliveryPickedUp), new DeliveryPickedUp { FollowId = Suivi });
        await broker.PublierAsync(Suivi, nameof(PositionUpdated), Position(48.84));
        await broker.PublierAsync(Suivi, nameof(DeliveryCompleted), new DeliveryCompleted { FollowId = Suivi });

        var evenements = await LireAsync(flux, 10);

        Assert.Equal(["etape", "position", "etape"], evenements.Select(e => e.Nom));
        Assert.Equal("PICKED_UP", evenements[0].Donnees.GetProperty("statut").GetString());
        Assert.Equal(48.84, evenements[1].Donnees.GetProperty("latitude").GetDouble());
        Assert.Equal("DELIVERED", evenements[2].Donnees.GetProperty("statut").GetString());
        // fin de livraison : le flux est terminé et l'abonnement au broker fermé
        Assert.Null(await flux.ReadLineAsync());
        Assert.False(broker.Abonnements.ContainsKey(Suivi));
    }

    [Fact]
    public async Task Stream_SendsHeartbeats_AndUnsubscribesWhenTheBrowserLeaves()
    {
        var reponse = await OuvrirAsync(passerelle.Client("alice"), FauxCoo.CommandeAliceEnCours);
        var flux = new StreamReader(await reponse.Content.ReadAsStreamAsync());
        await LireAsync(flux, 1);

        string? ligne;
        do
            ligne = await flux.ReadLineAsync();
        while (ligne is not null && !ligne.StartsWith(':'));
        Assert.Equal(": battement", ligne);

        var abonnement = passerelle.Factory.Broker.Abonnements[Suivi];
        reponse.Dispose();
        for (var i = 0; i < 50 && !abonnement.Ferme; i++)
            await Task.Delay(50);
        Assert.True(abonnement.Ferme);
    }

    [Fact]
    public async Task OtherUser_Gets403_AndAnonymous401()
    {
        var bob = await passerelle.Client("bob").GetAsync(Chemin(FauxCoo.CommandeAliceEnCours));
        var anonyme = await passerelle.Client().GetAsync(Chemin(FauxCoo.CommandeAliceEnCours));

        Assert.Equal(HttpStatusCode.Forbidden, bob.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonyme.StatusCode);
    }

    [Fact]
    public async Task InvalidId_Gives400_AndNoDriverYet_Gives409()
    {
        var alice = passerelle.Client("alice");

        Assert.Equal(HttpStatusCode.BadRequest, (await alice.GetAsync("/api/suivi/pas-un-id")).StatusCode);
        var sansLivreur = await alice.GetAsync(Chemin(FauxCoo.CommandeAlice));
        Assert.Equal(HttpStatusCode.Conflict, sansLivreur.StatusCode);
        Assert.Equal("Aucun livreur n'a encore accepté cette livraison.",
            (await sansLivreur.Content.ReadFromJsonAsync<ErreurApi>())!.Message);
    }

    [Fact]
    public async Task BrokerDown_Gives503()
    {
        await using var factory = new PasserelleFactory(passerelle.Front.Url, passerelle.Coo.Url, passerelle.Ps7,
            broker: new FauxBroker { Indisponible = true });
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-User", "alice");

        var reponse = await client.GetAsync(Chemin(FauxCoo.CommandeAliceEnCours));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, reponse.StatusCode);
    }

    [Fact]
    public void Filter_KeepsOnlyThisDelivery_AndPositionsAfterPickup()
    {
        var filtre = new FiltreSuivi(Suivi, recupere: false);
        MessageSuivi Message(string type, object corps) => new(type, JsonSerializer.Serialize(corps));

        Assert.Null(filtre.Filtrer(Message(nameof(PositionUpdated), Position(48.8))));
        Assert.Null(filtre.Filtrer(Message(nameof(DeliveryPickedUp), new DeliveryPickedUp { FollowId = Guid.NewGuid() })));
        Assert.False(filtre.Recupere);
        Assert.Equal("ACCEPTED", Statut(filtre.Filtrer(Message(nameof(JobAccepted),
            new JobAccepted { FollowId = Suivi, DriverId = Guid.NewGuid(), JobId = Guid.NewGuid() }))));

        Assert.Equal("PICKED_UP", Statut(filtre.Filtrer(Message(nameof(DeliveryPickedUp), new DeliveryPickedUp { FollowId = Suivi }))));
        Assert.True(filtre.Recupere);
        Assert.NotNull(filtre.Filtrer(Message(nameof(PositionUpdated), Position(48.8))));
        // position d'une autre livraison, position invalide, message illisible ou inconnu : ignorés
        Assert.Null(filtre.Filtrer(Message(nameof(PositionUpdated),
            new PositionUpdated { FollowId = Guid.NewGuid(), Position = new Position(48.8, 2.3) })));
        Assert.Null(filtre.Filtrer(Message(nameof(PositionUpdated), Position(120))));
        Assert.Null(filtre.Filtrer(new MessageSuivi(nameof(PositionUpdated), "pas du json")));
        Assert.Null(filtre.Filtrer(Message(nameof(NewDeliveryJob), new NewDeliveryJob { JobId = Guid.NewGuid() })));

        var echec = filtre.Filtrer(Message(nameof(DeliveryFailed),
            new DeliveryFailed { FollowId = Suivi, Reason = FailureReason.CUSTOMER_UNAVAILABLE }));
        Assert.Equal("FAILED", Statut(echec));
        Assert.True(echec!.Fin);
        // l'id du livreur n'est jamais transmis
        Assert.DoesNotContain("driver", JsonSerializer.Serialize(echec.Donnees), StringComparison.OrdinalIgnoreCase);
    }

    private static string? Statut(EvenementSuivi? evenement) =>
        evenement is null ? null : JsonSerializer.SerializeToElement(evenement.Donnees).GetProperty("statut").GetString();
}

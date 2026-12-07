using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Events;

namespace Gateway;

// événement envoyé au navigateur : "pret" (abonné), "position" (livreur après la récupération) ou "etape" (changement de statut)
public record EvenementSuivi(string Nom, object Donnees, bool Fin = false);

// trie les messages PS7 d'une livraison avant de les envoyer au client : seulement ce qu'il a le droit de voir
public sealed class FiltreSuivi(Guid followId, bool recupere)
{
    private static readonly JsonSerializerOptions Lecture = new() { PropertyNameCaseInsensitive = true };

    public bool Recupere { get; private set; } = recupere;

    // null = message ignoré (autre livraison, position avant la récupération, message illisible ou inconnu)
    public EvenementSuivi? Filtrer(MessageSuivi message)
    {
        try
        {
            switch (message.Type)
            {
                case nameof(PositionUpdated):
                    var position = JsonSerializer.Deserialize<PositionUpdated>(message.Corps, Lecture);
                    // le client ne voit pas le livreur aller jusqu'au restaurant
                    if (position?.FollowId != followId || !Recupere || position.Position.Validate().Count > 0)
                        return null;
                    return new EvenementSuivi("position", new
                    {
                        latitude = position.Position.Latitude,
                        longitude = position.Position.Longitude,
                        name = position.Position.Name,
                    });

                case nameof(JobAccepted):
                    return Etape(JsonSerializer.Deserialize<JobAccepted>(message.Corps, Lecture)?.FollowId, "ACCEPTED");

                case nameof(DeliveryPickedUp):
                    var etape = Etape(JsonSerializer.Deserialize<DeliveryPickedUp>(message.Corps, Lecture)?.FollowId, "PICKED_UP");
                    if (etape is not null)
                        Recupere = true;
                    return etape;

                case nameof(DeliveryCompleted):
                    return Etape(JsonSerializer.Deserialize<DeliveryCompleted>(message.Corps, Lecture)?.FollowId, "DELIVERED", fin: true);

                case nameof(DeliveryFailed):
                    return Etape(JsonSerializer.Deserialize<DeliveryFailed>(message.Corps, Lecture)?.FollowId, "FAILED", fin: true);

                default:
                    return null;
            }
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // seulement le nouveau statut : le front relit la commande au COO pour le reste (pas d'id de livreur)
    private EvenementSuivi? Etape(Guid? id, string statut, bool fin = false) =>
        id == followId ? new EvenementSuivi("etape", new { statut }, fin) : null;
}

public static class SuiviEndpoints
{
    // statuts COO où le repas est récupéré, et où la livraison est finie
    private static readonly string[] Recupere = ["PICKED_UP", "IN_TRANSIT", "ARRIVED"];
    private static readonly string[] Termine = ["DELIVERED", "FAILED", "CANCELLED", "CLOSED", "REJECTED"];
    private static readonly JsonSerializerOptions Ecriture = new(JsonSerializerDefaults.Web);

    // GET /api/suivi/{orderId} : suivi en direct de la page de suivi (Server-Sent Events). Remplace l'accès direct du navigateur
    // au broker : session obligatoire, commande de l'utilisateur, followId demandé au COO et événements filtrés.
    // Appelée une fois au démarrage dans Program.cs
    public static RouteHandlerBuilder MapSuivi(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/suivi/{orderId}", Suivre);

    private static async Task Suivre(string orderId, HttpContext context, CooClient coo, ISuiviBroker broker,
        IOptions<GatewayOptions> options)
    {
        if (!Guid.TryParse(orderId, out var commande))
        {
            await Erreurs.Ecrire(context, StatusCodes.Status400BadRequest, $"L'identifiant « {orderId} » n'est pas valide.");
            return;
        }

        if (!context.User.IsInRole(Acces.Admin) && await Ps7Endpoints.VerifierCommande(commande, context, coo) is { } refus)
        {
            await refus.ExecuteAsync(context);
            return;
        }

        SuiviCoo suivi;
        try
        {
            suivi = await coo.SuiviAsync(commande, context.RequestAborted);
        }
        catch (Exception e) when (CooClient.EstPanne(e, context))
        {
            await CooClient.Erreur(e).ExecuteAsync(context);
            return;
        }
        if (suivi.Statut != StatusCodes.Status200OK)
        {
            context.Response.StatusCode = suivi.Statut;
            context.Response.ContentType = suivi.TypeContenu ?? "application/json";
            await context.Response.WriteAsync(suivi.Corps ?? "");
            return;
        }
        if (suivi.Status is not null && Termine.Contains(suivi.Status))
        {
            await Erreurs.Ecrire(context, StatusCodes.Status409Conflict, "Cette livraison est terminée.");
            return;
        }
        if (suivi.FollowId is not { } followId)
        {
            await Erreurs.Ecrire(context, StatusCodes.Status409Conflict, "Aucun livreur n'a encore accepté cette livraison.");
            return;
        }

        IAbonnementSuivi abonnement;
        try
        {
            abonnement = broker.Abonner(followId);
        }
        catch (BrokerIndisponible e)
        {
            await Erreurs.Ecrire(context, StatusCodes.Status503ServiceUnavailable, e.Message);
            return;
        }
        Trace.Ajouter("activemq", $"abonnement suivi {followId:D}");

        using (abonnement)
        {
            var filtre = new FiltreSuivi(followId, suivi.Status is not null && Recupere.Contains(suivi.Status));
            await Diffuser(context, abonnement.Messages, filtre, options.Value.SuiviBattement);
        }
    }

    // écrit le flux SSE jusqu'à la fin de la livraison, la coupure du broker ou le départ du navigateur
    private static async Task Diffuser(HttpContext context, ChannelReader<MessageSuivi> messages, FiltreSuivi filtre,
        TimeSpan battement)
    {
        var ct = context.RequestAborted;
        var reponse = context.Response;
        reponse.ContentType = "text/event-stream";
        reponse.Headers.CacheControl = "no-cache, no-transform";
        reponse.Headers["X-Accel-Buffering"] = "no";
        context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        try
        {
            // le front relit alors la commande pour rattraper ce qui a pu se passer avant l'abonnement
            await Ecrire(reponse, new EvenementSuivi("pret", new { }), ct);
            while (true)
            {
                bool disponible;
                using (var attente = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    attente.CancelAfter(battement);
                    try
                    {
                        disponible = await messages.WaitToReadAsync(attente.Token);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        await reponse.WriteAsync(": battement\n\n", ct);
                        await reponse.Body.FlushAsync(ct);
                        continue;
                    }
                }
                if (!disponible)
                    return;

                while (messages.TryRead(out var message))
                {
                    if (filtre.Filtrer(message) is not { } evenement)
                        continue;
                    await Ecrire(reponse, evenement, ct);
                    if (evenement.Fin)
                        return;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // navigateur parti
        }
        catch (BrokerIndisponible)
        {
            // broker coupé : le flux se termine, le navigateur se reconnecte
        }
        catch (IOException)
        {
            // navigateur parti pendant l'écriture
        }
    }

    private static async Task Ecrire(HttpResponse reponse, EvenementSuivi evenement, CancellationToken ct)
    {
        await reponse.WriteAsync($"event: {evenement.Nom}\ndata: {JsonSerializer.Serialize(evenement.Donnees, Ecriture)}\n\n", ct);
        await reponse.Body.FlushAsync(ct);
    }
}

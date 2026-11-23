using System.Text.Json;
using Apache.NMS;
using Apache.NMS.ActiveMQ;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Events;

namespace Gateway;

// écoute les événements de PS7 sur ActiveMQ et renvoie les statuts de livraison au COO.
// abonnement durable : ce qui est publié pendant que la passerelle est arrêtée arrive au redémarrage
public sealed class SuiviLivraisons(IOptions<GatewayOptions> options, IServiceScopeFactory scopes, IPs7Client ps7,
    ILogger<SuiviLivraisons> logger) : BackgroundService
{
    // JobAccepted, DeliveryPickedUp, DeliveryCompleted et PositionUpdated passent tous par le topic de la livraison
    public const string Topic = "polyveroo.delivery.tracking.>";
    private const string ClientId = "polymiam-gateway";
    private const string Abonnement = "statuts-coo";

    // ce qu'on envoie au COO à chaque étape (il veut toute la séquence)
    private static readonly Dictionary<string, string[]> Statuts = new()
    {
        [nameof(JobAccepted)] = ["ASSIGNED"],
        [nameof(DeliveryPickedUp)] = ["AT_PICKUP", "PICKED_UP", "IN_TRANSIT"],
        [nameof(DeliveryCompleted)] = ["ARRIVED", "DELIVERED"],
    };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var brokerUrl = options.Value.BrokerUrl;
        if (string.IsNullOrWhiteSpace(brokerUrl))
        {
            logger.LogWarning("Gateway:BrokerUrl vide : les statuts de livraison ne sont pas renvoyés au COO");
            return;
        }

        // la boucle bloque sur Receive, on la sort du thread de démarrage
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await EcouterAsync(brokerUrl, stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                // broker arrêté ou COO injoignable : on se reconnecte, les messages non acquittés reviennent
                logger.LogWarning("Suivi des livraisons interrompu ({Message}), nouvel essai dans 5 s", e.Message);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ContinueWith(_ => { });
            }
        }
    }

    private async Task EcouterAsync(string brokerUrl, CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory(brokerUrl);
        using var connection = factory.CreateConnection();
        connection.ClientId = ClientId;
        connection.Start();
        using var session = connection.CreateSession(AcknowledgementMode.ClientAcknowledge);
        using var consumer = session.CreateDurableConsumer(session.GetTopic(Topic), Abonnement, null, false);
        logger.LogInformation("Suivi des livraisons : abonné à {Topic}", Topic);

        while (!stoppingToken.IsCancellationRequested)
        {
            if (consumer.Receive(TimeSpan.FromSeconds(1)) is not ITextMessage message)
                continue;
            if (!await TraiterAsync(message.NMSType, message.Text))
                throw new InvalidOperationException("statut pas envoyé au COO");
            message.Acknowledge();
        }
    }

    // false si le COO n'a pas pu être joint : le message sera relu
    public async Task<bool> TraiterAsync(string? type, string json)
    {
        if (type is null || !Statuts.TryGetValue(type, out var statuts))
            return true; // PositionUpdated : rien à faire côté COO

        Guid? commande;
        try
        {
            commande = Commande(type, json);
        }
        catch (Exception e) when (e is JsonException or System.ServiceModel.FaultException)
        {
            // mission introuvable ou message illisible : le relire ne changera rien
            logger.LogWarning("Événement {Type} ignoré : {Message}", type, e.Message);
            return true;
        }
        catch (Exception e) when (e is System.ServiceModel.CommunicationException or TimeoutException)
        {
            // PS7 injoignable : on relira le message
            logger.LogWarning("PS7 injoignable pour l'événement {Type} : {Message}", type, e.Message);
            return false;
        }
        if (commande is null)
            return true; // mission sans commande PolyMiam (créée par un autre client de PS7)

        using var scope = scopes.CreateScope();
        var coo = scope.ServiceProvider.GetRequiredService<CooClient>();
        return await coo.StatutsLivraisonAsync(commande.Value, statuts, logger);
    }

    private Guid? Commande(string type, string json)
    {
        var job = type == nameof(JobAccepted)
            ? ps7.GetJob(JsonSerializer.Deserialize<JobAccepted>(json)!.JobId)
            : ps7.GetJobByFollowId(JsonSerializer.Deserialize<AvecSuivi>(json)!.FollowId);
        return Guid.TryParse(job.Request?.Reference, out var orderId) ? orderId : null;
    }

    // DeliveryPickedUp et DeliveryCompleted ont juste le followId
    private record AvecSuivi(Guid FollowId);
}

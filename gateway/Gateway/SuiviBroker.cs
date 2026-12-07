using System.Threading.Channels;
using Apache.NMS;
using Apache.NMS.ActiveMQ;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Messaging;

namespace Gateway;

// message brut reçu sur le topic de suivi : NMSType (PositionUpdated, DeliveryPickedUp...) et JSON publié par PS7
public record MessageSuivi(string Type, string Corps);

// un abonnement au topic d'une livraison, fermé quand le navigateur se déconnecte
public interface IAbonnementSuivi : IDisposable
{
    ChannelReader<MessageSuivi> Messages { get; }
}

public interface ISuiviBroker
{
    // s'abonne au topic de suivi de la livraison. BrokerIndisponible si le broker ne répond pas
    IAbonnementSuivi Abonner(Guid followId);
}

public sealed class BrokerIndisponible(string message, Exception? cause = null) : Exception(message, cause);

// seule la passerelle parle au broker : le navigateur n'y a plus accès (plus de port WebSocket 61614).
// Une connexion OpenWire partagée (compte en lecture seule), une session et un consommateur par flux de suivi
public sealed class SuiviActiveMq(IOptions<GatewayOptions> options, ILogger<SuiviActiveMq> logger) : ISuiviBroker, IDisposable
{
    // au-delà, les plus anciens messages sont perdus : seules les dernières positions comptent
    private const int TailleTampon = 100;

    private readonly object _verrou = new();
    private readonly HashSet<Abonnement> _abonnements = [];
    private IConnection? _connexion;

    // abonnement au topic polyveroo.delivery.tracking.<followId>. Appelée par SuiviEndpoints à l'ouverture d'un flux
    public IAbonnementSuivi Abonner(Guid followId)
    {
        lock (_verrou)
        {
            try
            {
                var connexion = Connexion();
                var session = connexion.CreateSession(AcknowledgementMode.AutoAcknowledge);
                try
                {
                    var consommateur = session.CreateConsumer(session.GetTopic(BrokerDestinations.DeliveryTrackingTopic(followId)));
                    var abonnement = new Abonnement(this, session, consommateur);
                    _abonnements.Add(abonnement);
                    return abonnement;
                }
                catch
                {
                    session.Dispose();
                    throw;
                }
            }
            catch (Exception e) when (e is not BrokerIndisponible)
            {
                logger.LogWarning("Broker ActiveMQ injoignable : {Message}", e.Message);
                FermerConnexion(e);
                throw new BrokerIndisponible("Le suivi en direct est indisponible.", e);
            }
        }
    }

    // connexion partagée, ouverte au premier abonnement et rouverte après une coupure. Appelée sous le verrou
    private IConnection Connexion()
    {
        if (_connexion is not null)
            return _connexion;

        var settings = options.Value;
        var factory = new ConnectionFactory(settings.BrokerUrl);
        var connexion = string.IsNullOrEmpty(settings.BrokerPassword)
            ? factory.CreateConnection()
            : factory.CreateConnection(settings.BrokerUsername, settings.BrokerPassword);
        // coupure du broker : chaque flux se termine, le navigateur se reconnectera
        // (sur un autre thread : NMS appelle ce listener avec ses propres verrous pris)
        connexion.ExceptionListener += e => Task.Run(() =>
        {
            logger.LogWarning("Connexion au broker perdue : {Message}", e.Message);
            lock (_verrou)
            {
                if (ReferenceEquals(_connexion, connexion))
                    FermerConnexion(e);
            }
        });
        connexion.Start();
        _connexion = connexion;
        return connexion;
    }

    // ferme la connexion et termine tous les flux en cours. Appelée sous le verrou
    private void FermerConnexion(Exception? cause)
    {
        foreach (var abonnement in _abonnements.ToList())
            abonnement.Terminer(cause is null ? null : new BrokerIndisponible("Connexion au broker perdue.", cause));
        _abonnements.Clear();
        try { _connexion?.Dispose(); } catch { /* déjà fermée */ }
        _connexion = null;
    }

    private void Retirer(Abonnement abonnement)
    {
        lock (_verrou)
            _abonnements.Remove(abonnement);
    }

    public void Dispose()
    {
        lock (_verrou)
            FermerConnexion(null);
    }

    private sealed class Abonnement : IAbonnementSuivi
    {
        private readonly SuiviActiveMq _broker;
        private readonly Apache.NMS.ISession _session;
        private readonly IMessageConsumer _consommateur;
        private readonly Channel<MessageSuivi> _messages = Channel.CreateBounded<MessageSuivi>(
            new BoundedChannelOptions(TailleTampon) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        private int _termine;

        public Abonnement(SuiviActiveMq broker, Apache.NMS.ISession session, IMessageConsumer consommateur)
        {
            _broker = broker;
            _session = session;
            _consommateur = consommateur;
            _consommateur.Listener += message =>
            {
                if (message is ITextMessage texte && texte.Text is not null)
                    _messages.Writer.TryWrite(new MessageSuivi(texte.NMSType ?? "", texte.Text));
            };
        }

        public ChannelReader<MessageSuivi> Messages => _messages.Reader;

        // termine le flux (navigateur parti ou broker coupé) et libère le consommateur
        public void Terminer(Exception? erreur)
        {
            if (Interlocked.Exchange(ref _termine, 1) == 1)
                return;
            _messages.Writer.TryComplete(erreur);
            try { _consommateur.Dispose(); } catch { /* connexion déjà fermée */ }
            try { _session.Dispose(); } catch { /* connexion déjà fermée */ }
        }

        public void Dispose()
        {
            Terminer(null);
            _broker.Retirer(this);
        }
    }
}

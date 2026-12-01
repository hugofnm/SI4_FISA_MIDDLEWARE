using System.Runtime.CompilerServices;
using System.ServiceModel;
using Microsoft.Extensions.Options;
using Polyveroo.SharedLibrary.Contracts;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;
using Route = Polyveroo.SharedLibrary.Models.Route;

namespace Gateway;

// appels SOAP de la passerelle vers PS7 ; une interface pour pouvoir la remplacer par un faux PS7 dans les tests
public interface IPs7Client
{
    // relit une mission : pour le COO (ServiceEndpoints) et pour le tracé de la page de suivi
    DeliveryJob GetJob(Guid jobId);
    // position et état du suivi d'une livraison : lu par le COO pour la page de suivi
    DeliveryStatus GetDeliveryStatus(Guid followId);
    // infos d'un livreur : espace livreur et livreur auto
    Driver GetDriver(Guid driverId);
    // demande un devis de livraison : quand le COO prépare la livraison d'une commande
    Quote RequestQuote(DeliveryRequest request);
    // accepte un devis et crée la mission : quand le client paie
    DeliveryJob AcceptQuote(Guid quoteId);
    // annule une mission : quand le client annule sa commande
    void CancelJob(Guid jobId);
    // tracé restaurant -> client affiché sur la page de suivi
    Route ComputeFastestRoute(Position from, Position to);

    // côté livreur
    // tous les livreurs : vue campus, recherche du livreur d'un compte, livreur auto
    List<Driver> GetDrivers();
    // crée un livreur PS7 : première visite d'un livreur, ou nouveau livreur auto
    Driver CreateDriver(Driver driver);
    // en ligne / hors ligne / disponible : bouton de statut de l'espace livreur et livreur auto
    void SetDriverStatus(Guid driverId, DriverStatus status);
    // position d'un livreur hors livraison (point de rendez-vous, restaurant)
    void UpdateDriverPosition(Guid driverId, Position position);
    // missions sans livreur : espace livreur, vue campus, livreur auto
    List<DeliveryJob> GetPendingJobs();
    // missions en cours d'un livreur : espace livreur et vue campus
    List<DeliveryJob> GetDriverJobs(Guid driverId);
    // détail d'une mission pour un livreur (trajets, délais) : clic sur une mission, livreur auto
    JobDetails GetJobDetails(Guid jobId, Guid driverId);
    // tournée d'un livreur : carte de l'espace livreur
    Route GetDriverTour(Guid driverId);
    // un livreur accepte une mission, renvoie l'id de suivi (followId)
    Guid AcceptJob(Guid jobId, Guid driverId);
    // retrouve une mission par son id de suivi : routes /tracking de l'espace livreur
    DeliveryJob GetJobByFollowId(Guid followId);
    // position du livreur pendant une livraison, vue par le client
    void UpdateTrackingPosition(Guid followId, Position position);
    // repas récupéré au restaurant
    void ConfirmPickup(Guid followId);
    // livraison terminée
    void CompleteDelivery(Guid followId);
    // livraison en échec, avec un motif
    void ReportFailure(Guid followId, FailureReason reason);
}

// client WCF vers les 5 services PS7 : chaque méthode ci-dessous est un appel au service PS7 du même nom (voir IPs7Client).
// même principe que QuoteDependencies
public sealed class Ps7Client : IPs7Client
{
    private readonly ChannelFactory<IQuoteService> _quotes;
    private readonly ChannelFactory<IJobService> _jobs;
    private readonly ChannelFactory<IDriverService> _drivers;
    private readonly ChannelFactory<ITrackingService> _tracking;
    private readonly ChannelFactory<IRoutingService> _routing;

    // prépare une fabrique de connexions par service PS7, avec les adresses de la configuration. Créé une fois (singleton)
    public Ps7Client(IOptions<GatewayOptions> options)
    {
        var settings = options.Value;
        _quotes = CreateFactory<IQuoteService>(settings.QuoteServiceUrl);
        _jobs = CreateFactory<IJobService>(settings.JobServiceUrl);
        _drivers = CreateFactory<IDriverService>(settings.DriverServiceUrl);
        _tracking = CreateFactory<ITrackingService>(settings.TrackingServiceUrl);
        _routing = CreateFactory<IRoutingService>(settings.RoutingServiceUrl);
    }

    public DeliveryJob GetJob(Guid jobId) => Call(_jobs, client => client.GetJob(jobId));
    public DeliveryStatus GetDeliveryStatus(Guid followId) => Call(_tracking, client => client.GetDeliveryStatus(followId));
    public Driver GetDriver(Guid driverId) => Call(_drivers, client => client.GetDriver(driverId));
    public Quote RequestQuote(DeliveryRequest request) => Call(_quotes, client => client.RequestQuote(request));
    public DeliveryJob AcceptQuote(Guid quoteId) => Call(_quotes, client => client.AcceptQuote(quoteId));
    public void CancelJob(Guid jobId) => Call(_jobs, client => client.CancelJob(jobId));
    public Route ComputeFastestRoute(Position from, Position to) => Call(_routing, client => client.ComputeFastestRoute(from, to));

    public List<Driver> GetDrivers() => Call(_drivers, client => client.GetDrivers());
    public Driver CreateDriver(Driver driver) => Call(_drivers, client => client.CreateDriver(driver));
    public void SetDriverStatus(Guid driverId, DriverStatus status) => Call(_drivers, client => client.SetStatus(driverId, status));
    public void UpdateDriverPosition(Guid driverId, Position position) => Call(_drivers, client => client.UpdatePosition(driverId, position));
    public List<DeliveryJob> GetPendingJobs() => Call(_jobs, client => client.GetPendingJobs());
    public List<DeliveryJob> GetDriverJobs(Guid driverId) => Call(_jobs, client => client.GetDriverJobs(driverId));
    public JobDetails GetJobDetails(Guid jobId, Guid driverId) => Call(_jobs, client => client.GetJobDetails(jobId, driverId));
    public Route GetDriverTour(Guid driverId) => Call(_jobs, client => client.GetDriverTour(driverId));
    public Guid AcceptJob(Guid jobId, Guid driverId) => Call(_jobs, client => client.AcceptJob(jobId, driverId));
    public DeliveryJob GetJobByFollowId(Guid followId) => Call(_jobs, client => client.GetJobByFollowId(followId));
    public void UpdateTrackingPosition(Guid followId, Position position) => Call(_tracking, client => client.UpdatePosition(followId, position));
    public void ConfirmPickup(Guid followId) => Call(_tracking, client => client.ConfirmPickup(followId));
    public void CompleteDelivery(Guid followId) => Call(_tracking, client => client.CompleteDelivery(followId));
    public void ReportFailure(Guid followId, FailureReason reason) => Call(_tracking, client => client.ReportFailure(followId, reason));

    // fabrique de connexions SOAP vers une adresse, avec les délais et la taille max des réponses. Utilisée par le constructeur
    private static ChannelFactory<T> CreateFactory<T>(string url) where T : class
    {
        return new ChannelFactory<T>(
            // 30 s pour GetJobDetails qui appelle le routage
            // 4 Mo : JobDetails contient les tracés ORS
            new BasicHttpBinding { SendTimeout = TimeSpan.FromSeconds(30), OpenTimeout = TimeSpan.FromSeconds(10),
                MaxReceivedMessageSize = 4 * 1024 * 1024 },
            new EndpointAddress(url));
    }

    // ouvre une connexion, fait l'appel, puis la ferme (ou l'abandonne si erreur) ; note l'appel dans la trace. Utilisée par toutes les méthodes ci-dessus
    private static TResult Call<T, TResult>(ChannelFactory<T> factory, Func<T, TResult> action,
        [CallerMemberName] string operation = "") where T : class
    {
        // IJobService -> JobService.GetJob
        Trace.Ajouter("ps7", $"{typeof(T).Name[1..]}.{operation}");
        var client = factory.CreateChannel();
        var channel = (IClientChannel)client;
        try
        {
            var result = action(client);
            channel.Close();
            return result;
        }
        catch
        {
            channel.Abort();
            throw;
        }
    }

    // même chose pour les appels qui ne renvoient rien
    private static void Call<T>(ChannelFactory<T> factory, Action<T> action,
        [CallerMemberName] string operation = "") where T : class =>
        Call(factory, client =>
        {
            action(client);
            return true;
        }, operation);
}

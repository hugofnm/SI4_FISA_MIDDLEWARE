using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Polyveroo.QuoteService;
using Polyveroo.RoutingService.Haversine;
using Polyveroo.RoutingService.JCDecauxProxy;
using Polyveroo.RoutingService.OpenRouteService;
using Polyveroo.SharedLibrary.Caching;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;
using Xunit;
using RoutingServiceImpl = Polyveroo.RoutingService.Services.RoutingService;
using QuoteServiceImpl = Polyveroo.QuoteService.QuoteService;

namespace Polyveroo.TrackingService.Tests;

public class RoutingAndQuoteTests
{
    [Fact]
    public void GroupedRoute_PickedUpJobOnlyHasItsDropoff()
    {
        // ORS désactivé : version vol d'oiseau, pas besoin de clé ni de réseau
        var options = Options.Create(new OrsOptions { Enabled = false });
        var routing = new RoutingServiceImpl(
            new OrsClient(new HttpClient(), new Cache<OrsSummary>(), options),
            new HaversineEstimator(),
            // proxy injoignable : pas de Vélo'v, que de la marche (sinon le test dépend du proxy lancé en local)
            new JCDecauxProxyClient(Options.Create(new JCDecauxProxyOptions { Url = "http://localhost:1/JCDecauxProxyService.svc" })),
            options,
            NullLogger<RoutingServiceImpl>.Instance);
        var pickedUp = new DeliveryJob
        {
            Status = JobStatus.PICKED_UP,
            Request = new DeliveryRequest { Pickup = new Position(45.70, 4.80), Dropoff = new Position(45.76, 4.86) }
        };
        var pending = new DeliveryJob
        {
            Request = new DeliveryRequest { Pickup = new Position(45.758, 4.832), Dropoff = new Position(45.77, 4.89) }
        };

        var route = routing.ComputeGroupedRoute(new Position(45.757, 4.831), new List<DeliveryJob> { pickedUp, pending });

        // on ne garde que les arrêts, pas les étapes Vélo'v éventuelles entre deux
        var names = route.Steps.Select(s => s.Name).Where(n => n == "Départ" || n.Contains(" job ")).ToList();
        Assert.Equal(4, names.Count); // départ + dropoff du colis récupéré + pickup et dropoff de l'autre
        Assert.DoesNotContain($"Pickup job {pickedUp.Id}", names);
        Assert.Contains($"Dropoff job {pickedUp.Id}", names);
        Assert.True(names.IndexOf($"Pickup job {pending.Id}") < names.IndexOf($"Dropoff job {pending.Id}"));
        Assert.True(route.Duration > TimeSpan.Zero);
    }

    [Fact]
    public void Quote_KeepsRouteDistance_UntilTheJob()
    {
        var dependencies = new FakeQuoteDependencies();
        using var database = new TestDbFactory<QuoteDbContext>(options => new QuoteDbContext(options));
        var quotes = new QuoteServiceImpl(dependencies, database, Options.Create(new QuoteOptions()), NullLogger<QuoteServiceImpl>.Instance);

        var quote = quotes.RequestQuote(new DeliveryRequest
        {
            Pickup = new Position(45.7578, 4.8320),
            Dropoff = new Position(45.7606, 4.8596)
        });

        Assert.Equal(2500, quote.Distance);
        // (3 + 2,5 km * 1,20 + 1 article * 0,75) * 1 (3 livreurs dispo) * 1 (NORMAL)
        Assert.Equal(6.75m, quote.Price);
        quotes.AcceptQuote(quote.Id);
        Assert.Equal(2500, dependencies.CreatedFrom!.Distance);
    }

    [Fact]
    public void Quote_RefusedWithoutDriver()
    {
        // un livreur déjà en livraison peut regrouper : il compte, et le prix ne dépend plus du nombre de livreurs
        var dependencies = new FakeQuoteDependencies();
        dependencies.Drivers.Clear();
        dependencies.Drivers.Add(new Driver { Status = DriverStatus.DELIVERING });
        using var database = new TestDbFactory<QuoteDbContext>(options => new QuoteDbContext(options));
        var quotes = new QuoteServiceImpl(dependencies, database, Options.Create(new QuoteOptions()), NullLogger<QuoteServiceImpl>.Instance);
        var request = new DeliveryRequest
        {
            Pickup = new Position(45.7578, 4.8320),
            Dropoff = new Position(45.7606, 4.8596)
        };

        var quote = quotes.RequestQuote(request);

        Assert.Equal(6.75m, quote.Price);
        // 12 min de trajet + 3 min de préparation + 1 article + 2 min (pas HIGH)
        Assert.Equal(TimeSpan.FromMinutes(18), quote.EstimatedTime);

        // personne dans le rayon : pas de devis plutôt qu'une heure intenable
        dependencies.Drivers.Clear();
        Assert.Throws<CoreWCF.FaultException>(() => quotes.RequestQuote(request));
    }
}

using CoreWCF;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Polyveroo.DriverService;
using Polyveroo.DriverService.Storage;
using Polyveroo.QuoteService;
using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;
using Xunit;
using DriverServiceImpl = Polyveroo.DriverService.Services.DriverService;
using QuoteServiceImpl = Polyveroo.QuoteService.QuoteService;

namespace Polyveroo.TrackingService.Tests;

// ce qui est en base doit survivre à un redémarrage du service (nouvelle instance, même base)
public class PersistenceTests
{
    [Fact]
    public void Drivers_AreKeptInDatabase()
    {
        using var database = new TestDbFactory<DriverDbContext>(options => new DriverDbContext(options));
        var created = CreateDriverService(database).CreateDriver(new Driver { Name = " Alice ", Position = new Position(45.7578, 4.832) });
        var drivers = CreateDriverService(database);
        drivers.SetStatus(created.Id, DriverStatus.AVAILABLE);
        drivers.UpdatePosition(created.Id, new Position(45.76, 4.84, "Cordeliers"));

        var reloaded = CreateDriverService(database).GetDriver(created.Id);
        Assert.Equal("Alice", reloaded.Name);
        Assert.Equal(DriverStatus.AVAILABLE, reloaded.Status);
        Assert.Equal(45.76, reloaded.Position.Latitude);
        Assert.Equal("Cordeliers", reloaded.Position.Name);
        Assert.Single(CreateDriverService(database).GetAvailableDrivers(new Position(45.7578, 4.832)));

        drivers.DeleteDriver(created.Id);
        Assert.Throws<FaultException>(() => CreateDriverService(database).GetDriver(created.Id));
    }

    [Fact]
    public void DeliveringDriver_CannotBeDeleted()
    {
        using var database = new TestDbFactory<DriverDbContext>(options => new DriverDbContext(options));
        var drivers = CreateDriverService(database);
        var driver = drivers.CreateDriver(new Driver { Name = "Bob" });
        drivers.SetStatus(driver.Id, DriverStatus.DELIVERING);

        Assert.Throws<FaultException>(() => drivers.DeleteDriver(driver.Id));
        Assert.Single(drivers.GetDrivers());
    }

    [Fact]
    public void Quote_CanBeAcceptedAfterRestart_OnlyOnce_AndIsKept()
    {
        using var database = new TestDbFactory<QuoteDbContext>(options => new QuoteDbContext(options));
        var dependencies = new FakeQuoteDependencies();
        var quote = CreateQuoteService(database, dependencies).RequestQuote(Request());

        var job = CreateQuoteService(database, dependencies).AcceptQuote(quote.Id);

        Assert.Equal(quote.Id, dependencies.CreatedFrom!.Id);
        Assert.Equal(quote.Price, dependencies.CreatedFrom.Price);
        // 2e acceptation (réponse perdue, le client réessaie) : même mission, pas une 2e
        var again = CreateQuoteService(database, dependencies).AcceptQuote(quote.Id);
        Assert.Equal(job.Id, again.Id);
        // le devis accepté reste en base avec sa mission
        using var db = database.CreateDbContext();
        var stored = db.Quotes.Single(q => q.Id == quote.Id);
        Assert.Equal(job.Id, stored.JobId);
        Assert.False(stored.IsBeingAccepted);
    }

    [Fact]
    public void FailedAcceptance_LeavesQuoteAcceptable()
    {
        using var database = new TestDbFactory<QuoteDbContext>(options => new QuoteDbContext(options));
        var dependencies = new FakeQuoteDependencies { FailCreateJob = true };
        var quotes = CreateQuoteService(database, dependencies);
        var quote = quotes.RequestQuote(Request());

        Assert.Throws<FaultException>(() => quotes.AcceptQuote(quote.Id));
        dependencies.FailCreateJob = false;
        Assert.Equal(quote.Id, quotes.AcceptQuote(quote.Id).QuoteId);
    }

    [Fact]
    public void ExpiredQuotes_AreRefusedThenCleaned()
    {
        using var database = new TestDbFactory<QuoteDbContext>(options => new QuoteDbContext(options));
        var dependencies = new FakeQuoteDependencies();
        var quotes = CreateQuoteService(database, dependencies);
        var expired = quotes.RequestQuote(Request());
        var accepted = quotes.RequestQuote(Request());
        quotes.AcceptQuote(accepted.Id);
        using (var db = database.CreateDbContext())
        {
            foreach (var q in db.Quotes)
                q.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
            db.SaveChanges();
        }

        Assert.Throws<FaultException>(() => quotes.AcceptQuote(expired.Id));
        quotes.RequestQuote(Request());

        // l'expiré est supprimé, l'accepté est gardé, le nouveau est là
        using var check = database.CreateDbContext();
        Assert.Equal(2, check.Quotes.Count());
        Assert.DoesNotContain(check.Quotes, q => q.Id == expired.Id);
        Assert.Contains(check.Quotes, q => q.Id == accepted.Id);
    }

    private static DriverServiceImpl CreateDriverService(TestDbFactory<DriverDbContext> database) =>
        new(new DriverStore(database), Options.Create(new DriverOptions()), NullLogger<DriverServiceImpl>.Instance);

    private static QuoteServiceImpl CreateQuoteService(TestDbFactory<QuoteDbContext> database, IQuoteDependencies dependencies) =>
        new(dependencies, database, Options.Create(new QuoteOptions()), NullLogger<QuoteServiceImpl>.Instance);

    private static DeliveryRequest Request() => new()
    {
        Pickup = new Position(45.7578, 4.8320, "Bellecour"),
        Dropoff = new Position(45.7606, 4.8596, "Part-Dieu"),
        ItemCount = 2,
        Urgency = Urgency.HIGH
    };
}

using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Contracts;

public interface IQuoteService
{
    Quote RequestQuote(DeliveryRequest request);
    DeliveryJob AcceptQuote(Guid quoteId);
}

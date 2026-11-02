using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Contracts;

[ServiceContract]
public interface IQuoteService
{
    [OperationContract]
    Quote RequestQuote(DeliveryRequest request);
    [OperationContract]
    DeliveryJob AcceptQuote(Guid quoteId);
}

using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Contracts;

// Utilise : DeliveryRequest (demande du client), Quote (devis renvoyé), DeliveryJob (mission créée à l'acceptation).
// Utilisée par : QuoteService (implémentation) ; Ps7Client [passerelle] (demander et accepter un devis).
[ServiceContract]
public interface IQuoteService
{
    [OperationContract]
    Quote RequestQuote(DeliveryRequest request);
    [OperationContract]
    DeliveryJob AcceptQuote(Guid quoteId);
}

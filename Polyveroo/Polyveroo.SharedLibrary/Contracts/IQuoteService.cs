using System.ServiceModel;
using Polyveroo.SharedLibrary.Models;

namespace Polyveroo.SharedLibrary.Contracts;

// Rôle : contrat WCF du service de devis (demander un devis, l'accepter pour créer la mission).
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

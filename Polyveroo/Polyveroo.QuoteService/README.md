# QuoteService

Service CoreWCF accessible sur `http://localhost:5001/QuoteService.svc` (`?wsdl` pour le contrat).

`RequestQuote` valide la demande, récupère distance et durée auprès de RoutingService,
puis le nombre de livreurs disponibles auprès de DriverService. Le prix en euros est :

`(BasePrice + distanceKm × PricePerKilometer + ItemCount × PricePerItem) × facteurDisponibilité × facteurUrgence`

Les facteurs de disponibilité sont 1,30 pour 0 livreur, 1,15 pour 1 ou 2, et 1 sinon.
Les facteurs d'urgence sont 0,90 (LOW), 1 (NORMAL) et 1,30 (HIGH).
Le délai ajoute au trajet ORS 20 minutes si aucun livreur n'est disponible,
5 minutes s'il y en a 1 ou 2, ainsi que 3 minutes de préparation,
1 minute par article et 2 minutes supplémentaires pour LOW ou NORMAL.

Les paramètres et les adresses des trois services appelés sont dans `appsettings.json`.
Les devis sont conservés en mémoire pendant 15 minutes par défaut. Un devis expiré
ou déjà accepté ne peut pas créer une autre mission. Un redémarrage efface les devis.
Le cache des itinéraires est géré par RoutingService ; la disponibilité est relue
pour chaque demande afin d'éviter une information périmée.

DriverService doit exposer `IDriverService` à l'adresse configurée pour que la
création des devis fonctionne. Son implémentation n'est pas encore dans ce dépôt.

Les tests de calcul, validation, expiration, acceptation et concurrence se lancent avec :

```sh
dotnet run --project Polyveroo/Polyveroo.QuoteService.Tests/Polyveroo.QuoteService.Tests.csproj
```

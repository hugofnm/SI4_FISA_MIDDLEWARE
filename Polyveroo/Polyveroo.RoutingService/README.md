# Polyveroo.RoutingService

Calcule les itinéraires des livreurs avec [OpenRouteService](https://openrouteservice.org/) (ORS).
Service SOAP (CoreWCF) qui implémente `IRoutingService` de la SharedLibrary.

- Endpoint : `http://localhost:5081/RoutingService.svc`
- WSDL : `http://localhost:5081/RoutingService.svc?wsdl`

| Opération | Appel ORS | Résultat |
|---|---|---|
| `ComputeFastestRoute(from, to)` | `POST v2/directions/foot-walking` avec `preference = fastest` | steps Départ et Arrivée, distance (m) et durée |
| `ComputeGroupedRoute(start, jobs)` | `POST optimization` (VROOM), chaque job = un pickup puis un dropoff | Départ puis les pickups / dropoffs dans l'ordre optimisé |

Une position invalide ou une erreur ORS (point introuvable, clé invalide, timeout de 10 s) renvoie une `FaultException`.

## Lancer

La clé ORS ne va jamais dans `appsettings.json`, elle passe par les user-secrets (à faire une fois) :

```bash
dotnet user-secrets set "OpenRouteService:ApiKey" "<clé>" --project Polyveroo/Polyveroo.RoutingService
dotnet run --project Polyveroo/Polyveroo.RoutingService
```

Les requêtes de test sont dans `RoutingService.insomnia.json` (Insomnia > Import > From File).

## Limites

- à pied uniquement pour l'instant, les vélos JCDecaux (stations via JCDecauxProxyService) restent à brancher
- l'urgence et les échéances ne sont pas prises en compte dans l'ordre de la tournée, `DeliveryJob` n'a pas de champ échéance
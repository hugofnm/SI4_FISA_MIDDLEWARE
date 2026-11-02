# Polyveroo.RoutingService

Calcule les itinéraires des livreurs avec [OpenRouteService](https://openrouteservice.org/) (ORS).
Service SOAP (CoreWCF) qui implémente `IRoutingService` de la SharedLibrary.

- Endpoint : `http://localhost:5081/RoutingService.svc`
- WSDL : `http://localhost:5081/RoutingService.svc?wsdl`

| Opération | Appel ORS | Résultat |
|---|---|---|
| `ComputeFastestRoute(from, to)` | `POST v2/directions/foot-walking` avec `preference = fastest`, puis la variante vélo (voir plus bas) | le plus rapide entre la marche seule (Départ, Arrivée) et marche → vélo → marche (Départ, Prise vélo, Dépôt vélo, Arrivée), distance (m) et durée |
| `ComputeGroupedRoute(start, jobs)` | `POST optimization` (VROOM), chaque job = un pickup puis un dropoff | Départ puis les pickups / dropoffs dans l'ordre optimisé |

### Variante vélo JCDecaux

Les stations sont choisies par `JCDecauxProxyService.GetClosestStation` (à vol d'oiseau sur son cache, sans ORS) :
station avec un vélo dispo la plus proche du départ, station avec une place libre la plus proche de l'arrivée.
Ensuite 3 appels ORS : marche jusqu'à la 1re station, `cycling-regular` entre les stations, marche jusqu'à l'arrivée.
On s'arrête dès que le cumul dépasse la marche seule, donc souvent moins de 3 appels.

Pas de vélo (on garde la marche) si : pas de station, stations de 2 contrats différents, même station au départ et à l'arrivée,
ou proxy / ORS en erreur sur cette partie (juste un warning dans les logs).

Une position invalide ou une erreur ORS (point introuvable, clé invalide, timeout de 10 s) renvoie une `FaultException`.

## Lancer

La clé ORS ne va jamais dans `appsettings.json`, elle passe par les user-secrets (à faire une fois) :

```bash
dotnet user-secrets set "OpenRouteService:ApiKey" "<clé>" --project Polyveroo/Polyveroo.RoutingService
dotnet run --project Polyveroo/Polyveroo.RoutingService
```

Pour la variante vélo, lancer aussi `Polyveroo.JCDecauxProxyService` (URL dans `JCDecauxProxy:Url`, par défaut `http://localhost:5034/JCDecauxProxyService.svc`).
Sans lui, tout marche quand même, à pied uniquement.
Pour tester le vélo il faut une ville JCDecaux (Lyon, Toulouse, Nantes...), Nice n'en est pas une.

Les requêtes de test sont dans `RoutingService.insomnia.json` (Insomnia > Import > From File).

## Limites

- une seule combinaison de stations testée (la plus proche du départ et de l'arrivée), pas forcément la meilleure.
  V2 prévue : `GetClosestStations(position, needBike, count)` côté proxy + 2 appels ORS `/v2/matrix` pour comparer 3 × 3 combinaisons
- pas encore de cache sur les appels ORS
- l'urgence et les échéances ne sont pas prises en compte dans l'ordre de la tournée, `DeliveryJob` n'a pas de champ échéance
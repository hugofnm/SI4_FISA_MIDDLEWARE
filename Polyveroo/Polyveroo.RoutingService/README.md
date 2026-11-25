# Polyveroo.RoutingService

Calcule les itinéraires des livreurs avec [OpenRouteService](https://openrouteservice.org/) (ORS).
Service SOAP (CoreWCF) qui implémente `IRoutingService` de la SharedLibrary.

- Endpoint : `http://localhost:5081/RoutingService.svc`
- WSDL : `http://localhost:5081/RoutingService.svc?wsdl`

| Opération | Appel ORS | Résultat |
|---|---|---|
| `ComputeFastestRoute(from, to)` | `POST openrouteservice/v2/directions/foot-walking` avec `preference = fastest`, puis la variante vélo (voir plus bas) | le plus rapide entre la marche seule (Départ, Arrivée) et marche → vélo → marche (Départ, Prise vélo, Dépôt vélo, Arrivée), distance (m) et durée |
| `ComputeGroupedRoute(start, jobs)` | `POST vroom/v0` (VROOM) pour l'ordre des arrêts (chaque job = un pickup puis un dropoff, sauf un colis déjà récupéré (`PICKED_UP`) qui n'a plus que son dropoff), puis chaque étape comme `ComputeFastestRoute` | Départ puis les pickups / dropoffs dans l'ordre optimisé, avec les stations Vélo'v des étapes faites à vélo ; durée, distance et tracé = somme des étapes |
| `EstimateRoute(from, to)` | aucun (version simple, voir plus bas) | Départ et Arrivée, distance et durée estimées à pied à vol d'oiseau |

Pour juste comparer des distances (trier des livreurs, des stations...), pas besoin d'appeler ce service :
`Position.DistanceTo` de la SharedLibrary donne la distance à vol d'oiseau en local, sans appel réseau.
`EstimateRoute` sert quand on veut une durée de trajet cohérente avec le reste du routing sans consommer de quota ORS.

### Variante vélo JCDecaux

Les stations sont choisies par `JCDecauxProxyService.GetClosestStation` (à vol d'oiseau sur son cache, sans ORS) :
station avec un vélo dispo la plus proche du départ, station avec une place libre la plus proche de l'arrivée.
Ensuite 3 appels ORS : marche jusqu'à la 1re station, `cycling-regular` entre les stations, marche jusqu'à l'arrivée.
On s'arrête dès que le cumul dépasse la marche seule, donc souvent moins de 3 appels.

Pas de vélo (on garde la marche) si : pas de station, stations de 2 contrats différents, même station au départ et à l'arrivée,
ou proxy / ORS en erreur sur cette partie (juste un warning dans les logs).

## Deux versions : ORS et vol d'oiseau

- **avancée** (par défaut) : les vrais trajets par les rues, calculés par ORS.
- **simple** (`HaversineEstimator`, sans API) : distance à vol d'oiseau (`Position.DistanceTo`, haversine) × 1,3 pour les
  détours des rues, à 5 km/h à pied (la vitesse d'ORS) et 15 km/h à vélo. La tournée groupée passe toujours au point le
  plus proche (pickup pas encore fait ou dropoff d'un colis déjà récupéré). Le ×1,3 vient de nos tests : le trajet ORS
  fait 1,3 à 1,5 fois le vol d'oiseau à Lyon et à Sophia.

La version simple est utilisée :
- partout si `OpenRouteService:Enabled` vaut `false` (dev sans clé, ou pour ne pas griller le quota) ;
- en secours quand ORS est indisponible : timeout (10 s), ORS injoignable, HTTP 429 (trop de requêtes dans la minute),
  HTTP 403 (quota du jour dépassé, mais aussi clé refusée, ORS renvoie le même code), HTTP 410 (URL retirée) ou HTTP 5xx. Après une de ces
  erreurs on n'appelle plus ORS pendant 1 min (`PauseAfterError`), sinon chaque requête attendrait encore le timeout.
  Les trajets déjà en cache restent servis pendant la pause.

Les autres erreurs restent des `FaultException` : position invalide, point introuvable par ORS (ex. en mer),
clé ORS absente de la configuration.

## Lancer

La clé ORS ne va jamais dans `appsettings.json`, elle passe par les user-secrets (à faire une fois) :

```bash
dotnet user-secrets set "OpenRouteService:ApiKey" "<clé>" --project Polyveroo/Polyveroo.RoutingService
dotnet run --project Polyveroo/Polyveroo.RoutingService
```

Pour la variante vélo, lancer aussi `Polyveroo.JCDecauxProxyService` (URL dans `JCDecauxProxy:Url`, par défaut `http://localhost:5034/JCDecauxProxyService.svc`).
Sans lui, tout marche quand même, à pied uniquement.
Pour tester le vélo il faut une ville JCDecaux (Lyon, Toulouse, Nantes...), Nice n'en est pas une.

Les requêtes de test sont dans `docs/test-endpoint/RoutingService.insomnia.json` (Insomnia > Import > From File).

## Cache

Les itinéraires ORS (`openrouteservice/v2/directions`, à pied et à vélo) sont gardés dans un `Cache<OrsSummary>` (SharedLibrary),
clé `profil|from|to`, TTL de 24 h (`OpenRouteService:DirectionsTtl`) :

- à pied et à vélo il n'y a pas de trafic, un trajet entre deux points ne change pas d'une heure à l'autre.
  On le rafraîchit quand même une fois par jour pour suivre les mises à jour de la carte.
- les mêmes trajets reviennent souvent : au devis (QuoteService) puis pour le job (JobService), à chaque devis entre
  les mêmes adresses, et surtout le trajet à vélo entre deux stations, qui sert pour toutes les livraisons du même coin.
- l'offre gratuite d'ORS limite le nombre d'appels par jour, il ne faut pas tomber à court avant l'oral.

Une erreur ORS n'est pas mise en cache, la requête suivante refait l'appel.

Pas de cache pour :
- `ComputeGroupedRoute` (`optimization`) : le départ est la position actuelle du livreur, qui change à chaque appel,
  donc la même clé ne reviendrait quasiment jamais.
- les stations JCDecaux : le nombre de vélos change tout le temps, et `JCDecauxProxyService` les garde déjà 60 s.

## Limites

- une seule combinaison de stations testée (la plus proche du départ et de l'arrivée), pas forcément la meilleure.
  V2 prévue : `GetClosestStations(position, needBike, count)` côté proxy + 2 appels ORS `/v2/matrix` pour comparer 3 × 3 combinaisons
- l'ordre de la tournée est optimisé à pied (VROOM n'a qu'un profil par véhicule) ; seules les étapes, une fois l'ordre
  fixé, passent en Vélo'v quand c'est plus rapide
- l'ordre de la tournée ne tient pas compte des heures promises (`DeliveryJob.Deadline`) : c'est JobService qui vérifie après coup que la tournée finit à temps, et qui refuse le regroupement sinon (voir `docs/architecture.md`)
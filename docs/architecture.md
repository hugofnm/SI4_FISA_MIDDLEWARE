# Architecture de Polyveroo

Ce document regroupe les choix de conception demandés par le sujet ([consignes](Polyveroo-consignes.md), section 6) :
découpage des services, messagerie, persistance, politique tarifaire, trajets et regroupement, cache et nettoyage.
Le détail de chaque service est dans son README.

## Vue d'ensemble

```mermaid
flowchart LR
    Client([Client]) --> Quote[QuoteService :5001]
    Client -. suivi .-> Broker
    Livreur([Livreur]) --> Job[JobService :5002]
    Livreur --> Tracking[TrackingService :5004]
    Livreur --> Driver[DriverService :5003]
    Quote --> Routing[RoutingService :5081]
    Quote --> Driver
    Quote --> Job
    Job --> Routing
    Job --> Driver
    Tracking --> Job
    Tracking --> Driver
    Routing --> Proxy[JCDecauxProxyService :5034]
    Routing --> ORS[(OpenRouteService)]
    Proxy --> JCD[(API JCDecaux)]
    Job -- événements --> Broker[(ActiveMQ :61616)]
    Tracking -- événements --> Broker
    Broker -. nouvelles missions .-> Livreur
    Quote --> DB[(PostgreSQL :5432)]
    Job --> DB
    Driver --> DB
```

Tous les services sont des serveurs SOAP CoreWCF auto-hébergés (ASP.NET Core + `BasicHttpBinding`), un rôle par service.
Les contrats (`[ServiceContract]`), les objets échangés et les événements sont dans `Polyveroo.SharedLibrary`, référencée par tous.
ActiveMQ et PostgreSQL tournent dans Docker, avec un seul `compose.yaml` dans le dossier `Polyveroo`.

| Service | Port | Rôle | Appelle | Données conservées |
|---|---|---|---|---|
| QuoteService | 5001 | Devis : prix et délai, acceptation | Routing, Driver, Job | base `polyveroo_quotes` : table `quotes` |
| JobService | 5002 | Missions : création, consultation, acceptation, récupération du colis, fin | Driver, Routing, ActiveMQ | base `polyveroo_jobs` : tables `jobs` et `pending_events` |
| DriverService | 5003 | Livreurs : CRUD, statut, position, livreurs disponibles autour d'un point | aucun | base `polyveroo_drivers` : table `drivers` |
| TrackingService | 5004 | Suivi : position, colis récupéré, fin de livraison, statut courant | Job, Driver, ActiveMQ | aucune (relit Job et Driver) |
| JCDecauxProxyService | 5034 | Stations JCDecaux, station la plus proche avec vélo ou place libre | API JCDecaux | cache |
| RoutingService | 5081 | Itinéraires à pied et à vélo JCDecaux, tournées groupées | ORS, proxy JCDecaux | cache |
| ActiveMQ | 61616 (console 8161) | Broker de messages (MoM) | | messages persistants |
| PostgreSQL 17 | 5432 | Base de données, une base par service | | volume Docker `postgres-data` |

Pourquoi ce découpage :

- chaque service correspond à une question métier : combien ça coûte (Quote), qui livre quoi (Job), où sont les livreurs (Driver),
  où en est ma livraison (Tracking), par où passer (Routing), où sont les vélos (proxy JCDecaux).
- RoutingService et DriverService sont utilisés par plusieurs services, les mettre à part évite de dupliquer les appels ORS et les règles de disponibilité.
- le proxy JCDecaux isole la clé API JCDecaux et son cache. Il n'appelle jamais RoutingService pour ne pas créer de cycle.
- il n'y a pas de dépendance circulaire : Quote -> Job -> Driver / Routing -> proxy, et Tracking -> Job / Driver.
- JobService est le seul à modifier une mission, TrackingService passe par lui pour changer son statut.

## Messagerie (ActiveMQ)

Le broker est ActiveMQ Classic, lancé par le `compose.yaml` du dossier `Polyveroo` (image modifiée dans `docker/activemq`). On utilise des **topics** :
une nouvelle mission doit arriver à tous les livreurs, et une livraison peut être suivie par plusieurs écrans.

| Topic | Événement(s) | Publié par | Reçu par |
|---|---|---|---|
| `polyveroo.delivery.jobs.new` | `NewDeliveryJob { JobId }` | JobService, à la création de la mission | les livreurs (`TrackingClient -- --drivers`) |
| `polyveroo.delivery.jobs.accepted` | `JobAccepted { JobId, DriverId, FollowId }` | JobService, à l'acceptation | le client qui attend sa mission (`TrackingClient -- --job <jobId>`) |
| `polyveroo.delivery.tracking.<followId>` | `JobAccepted`, `PositionUpdated`, `DeliveryPickedUp`, `DeliveryCompleted` | JobService puis TrackingService | le client de suivi (abonnement durable) |

- Les messages sont du JSON (texte), persistants, avec le type d'événement dans `NMSType`.
- Le topic de suivi est propre à chaque livraison (scénario 4). Il est créé par ActiveMQ au premier message, publié par JobService à l'acceptation.
- L'abonnement de suivi est **durable** : un client déconnecté retrouve les positions publiées pendant son absence.
- JobService enregistre ses événements dans la table `pending_events`, dans la même transaction que la mission, avant de les publier (outbox).
  Si le broker est arrêté ils restent en base et sont réessayés toutes les 5 s : une mission n'est jamais perdue, son événement part au retour du broker.
  Un événement peut donc être reçu deux fois, les consommateurs peuvent dédoublonner avec la propriété `EventId`.
- Avec le regroupement, un livreur peut avoir plusieurs livraisons en cours : `UpdatePosition` publie sa position sur le topic de chacune.

## Persistance (PostgreSQL)

Les services qui ont des données à garder les enregistrent dans PostgreSQL, avec EF Core (provider Npgsql) :

| Base | Service | Tables | Ce qui est gardé |
|---|---|---|---|
| `polyveroo_quotes` | QuoteService | `quotes` | devis (demande, prix, délai, distance, expiration) ; un devis accepté garde l'id de sa mission |
| `polyveroo_jobs` | JobService | `jobs`, `pending_events` | missions (demande, prix, distance, heure promise, statut, livreur, followId) et événements pas encore publiés |
| `polyveroo_drivers` | DriverService | `drivers` | livreurs (nom, statut, dernière position) |

- **une base par service** dans le même serveur PostgreSQL : chaque service est le seul à lire et écrire ses tables, les autres passent par
  ses opérations SOAP. On peut donc changer le modèle d'un service sans casser les autres, comme pour le découpage des services.
- la demande et ses positions sont des colonnes de la table (types possédés EF Core, `Request_Pickup_Latitude`...), les enums sont en texte :
  la base reste lisible avec `psql` ou un client SQL.
- chaque service crée sa base et ses tables au premier démarrage (`EnsureCreated`, avec quelques essais le temps que PostgreSQL démarre).
  Il n'y a pas de migrations : si le modèle change, `docker compose down -v` puis `up -d` repart d'une base vide.
- **concurrence** : `DeliveryJob.Status` et `IsBeingAccepted` d'un devis sont des jetons de concurrence. Si deux livreurs acceptent la même mission
  au même moment (même avec deux instances de JobService), la deuxième écriture échoue au lieu d'écraser la première.
- TrackingService n'a pas de base : il n'a pas d'état propre, il relit JobService et DriverService.
- RoutingService et le proxy JCDecaux n'ont que des caches (voir [Cache](#cache)) : ce sont des copies de données externes qui expirent,
  les garder en mémoire suffit et un redémarrage les reconstruit.
- PostgreSQL n'écoute que sur la machine locale, sans mot de passe (`trust`) : rien de secret dans le dépôt. Pour une vraie installation il faudrait
  un mot de passe (`POSTGRES_PASSWORD`) passé aux services par variable d'environnement (`ConnectionStrings__Jobs`...).
- les tests utilisent SQLite en mémoire avec le même modèle EF : pas besoin de Docker pour `dotnet test` ni pour la CI.

## Les six scénarios

| Scénario | Appel | Ce qui se passe |
|---|---|---|
| 1. Devis | `QuoteService.RequestQuote(request)` | distance et durée via RoutingService, livreurs disponibles via DriverService, calcul du prix et du délai |
| 2. Acceptation du devis | `QuoteService.AcceptQuote(quoteId)` | JobService crée la mission (id, distance, prix, heure promise) et publie `NewDeliveryJob`. Le client attend l'acceptation par un livreur avec `JobService.GetJob(jobId)` ou en écoutant `JobAccepted` |
| 3. Consultation par un livreur | `JobService.GetPendingJobs()` puis `JobService.GetJobDetails(jobId, driverId)` | trajet le plus rapide (à pied ou vélo), tournée avec les missions en cours du livreur, missions en attente regroupables, respect des heures promises |
| 4. Acceptation par un livreur | `JobService.AcceptJob(jobId, driverId)` | génère le `followId`, publie `JobAccepted` (topic global + topic de la livraison), passe le livreur `DELIVERING` |
| 5. Position du livreur | `TrackingService.UpdatePosition(followId, position)` (et `ConfirmPickup(followId)`) | met à jour le livreur dans DriverService, publie `PositionUpdated` (et `DeliveryPickedUp`) |
| 6. Fin et nettoyage | `TrackingService.CompleteDelivery(followId)` | publie `DeliveryCompleted`, mission `DELIVERED`, livreur remis `AVAILABLE` s'il n'a plus rien, voir [Nettoyage](#nettoyage-scénario-6) |

À tout moment, `TrackingService.GetDeliveryStatus(followId)` donne le statut et la position actuelle sans passer par le broker.

```mermaid
sequenceDiagram
    actor C as Client
    actor L as Livreur
    participant Q as QuoteService
    participant J as JobService
    participant D as DriverService
    participant R as RoutingService
    participant T as TrackingService
    participant B as ActiveMQ

    C->>Q: RequestQuote(request)
    Q->>R: ComputeFastestRoute(pickup, dropoff)
    Q->>D: GetAvailableDrivers(pickup)
    Q-->>C: Quote (prix, délai, distance)
    C->>Q: AcceptQuote(quoteId)
    Q->>J: CreateJob(quote)
    J->>B: NewDeliveryJob (jobs.new)
    Q-->>C: DeliveryJob (PENDING)
    B-->>L: NewDeliveryJob
    L->>J: GetJobDetails(jobId, driverId)
    J->>D: GetDriver(driverId)
    J->>R: ComputeFastestRoute + ComputeGroupedRoute
    J-->>L: JobDetails (trajet, tournée, regroupement)
    L->>J: AcceptJob(jobId, driverId)
    J->>B: JobAccepted (jobs.accepted + tracking.followId)
    J->>D: SetStatus(DELIVERING)
    J-->>L: followId
    B-->>C: JobAccepted (followId)
    loop pendant la livraison
        L->>T: UpdatePosition(followId, position)
        T->>D: UpdatePosition(driverId, position)
        T->>B: PositionUpdated (tracking.followId)
        B-->>C: PositionUpdated
    end
    L->>T: CompleteDelivery(followId)
    T->>B: DeliveryCompleted
    T->>J: CompleteJob(followId)
    J->>D: SetStatus(AVAILABLE)
    B-->>C: DeliveryCompleted (le client supprime son abonnement)
```

## Politique tarifaire

```text
prix = (BasePrice + distanceKm × PricePerKilometer + ItemCount × PricePerItem + Weight × PricePerKilogram) × facteurDisponibilité × facteurUrgence
```

| Paramètre | Valeur | Justification |
|---|---|---|
| `BasePrice` | 3,00 € | prise en charge, même pour une petite course |
| `PricePerKilometer` | 1,20 € | la distance est celle de l'itinéraire réel (ORS), pas à vol d'oiseau |
| `PricePerItem` | 0,75 € | voir le choix du critère plus bas |
| `PricePerKilogram` | 1,00 € | un colis lourd fatigue plus le livreur à pied ou à vélo ; `Weight` (kg) vaut 0 si le client ne le connait pas |
| disponibilité | ×1,30 si aucun livreur libre, ×1,15 pour 1 ou 2, ×1 sinon | quand il y a peu de livreurs `AVAILABLE` dans un rayon de 10 km, la course est plus chère et plus longue. Les livreurs `DELIVERING` ne comptent pas : ils pourront peut-être regrouper la mission, mais pas tout de suite |
| urgence | ×0,90 LOW, ×1 NORMAL, ×1,30 HIGH | une livraison urgente ne peut pas attendre un regroupement |

Délai annoncé = durée du trajet + attente d'un livreur (20 min si aucun, 5 min pour 1 ou 2) + 3 min de préparation + 1 min par article
+ 2 min si l'urgence n'est pas HIGH. Ce délai devient l'**heure promise** de la mission (`DeliveryJob.Deadline`) à l'acceptation du devis.

Critères choisis : le **nombre d'articles** et le **poids**. Le nombre d'articles est toujours connu et c'est ce qui remplit le sac
du livreur ; le poids est facultatif (0 par défaut) mais un repas lourd coûte plus à porter. PolyMiam estime le poids
selon la catégorie des plats (`front-end/public/utils/poids.js`), le COO ne le donnant pas.
Les valeurs sont dans `Polyveroo.QuoteService/appsettings.json`. Un devis reste valable 15 min et ne peut être accepté qu'une fois.

## Trajet le plus rapide et regroupement

**Pourquoi OpenRouteService.** ORS fournit les itinéraires à pied (`foot-walking`) et à vélo (`cycling-regular`) sur le vrai réseau de rues,
avec distance et durée, et une API d'optimisation de tournées (VROOM). Réécrire un calcul d'itinéraire n'apporterait rien au projet.
Le backend garde les décisions métier : choix à pied ou à vélo, ordre des livraisons, regroupement, respect des heures promises.
`JobDetails.Approach` est le trajet du livreur jusqu'au restaurant (`ComputeWalkingRoute` : à pied par les rues, sans Vélo'v,
le livreur vient avec ses moyens). Le client, lui, ne voit que le trajet restaurant -> chez lui (`GET /api/ps7/jobs/{jobId}/route`
dans la passerelle, réservé au client de la commande) et la position du livreur seulement après la récupération du repas.
`Route.Path` contient le tracé ORS (GeoJSON pour un trajet, polyline VROOM décodée pour une tournée) que l'espace livreur dessine
sur la carte ; il est vide quand on retombe sur le vol d'oiseau (ORS indisponible ou sans clé). Les clients SOAP qui reçoivent un
`Route` acceptent 4 Mo de réponse, les 64 Ko par défaut ne suffisent pas pour un trajet de 10 km.

**Trajet simple** (`RoutingService.ComputeFastestRoute`) : on compare la marche seule avec marche -> vélo JCDecaux -> marche
(station avec un vélo la plus proche du départ, station avec une place la plus proche de l'arrivée) et on garde le plus rapide.
Si ORS est indisponible (quota, panne, timeout) on retombe sur une estimation à vol d'oiseau × 1,3 à 5 km/h ou 15 km/h, pour ne pas bloquer les devis.

**Consultation d'une mission** (`JobService.GetJobDetails(jobId, driverId)`) :

1. le livreur doit être connu, pas `OFFLINE`, et avoir envoyé sa position ;
2. `Route` : trajet le plus rapide pickup -> dropoff (à pied ou vélo) ;
3. `Tour` : tournée depuis la position du livreur avec **ses missions en cours** + la mission consultée, optimisée par ORS
   (pickup avant dropoff pour chaque colis, un colis déjà récupéré n'a plus que son dropoff) ;
4. `DeadlinesRespected` : la tournée doit se terminer avant l'heure promise de chacune de ses missions.
   C'est ce qui permet à un livreur déjà en livraison d'ajouter la mission seulement si les délais le permettent ;
5. regroupement : on essaie d'ajouter une par une les missions en attente dont le pickup est à moins de 1 km de celui de la mission
   (2 au maximum), et on garde celles qui ne font dépasser aucune heure promise. Leurs identifiants sont dans `GroupedJobIds`,
   le livreur les accepte ensuite avec `AcceptJob` comme les autres.

Le rayon (1 km) et le nombre maximum (2) sont dans `Polyveroo.JobService/appsettings.json` : chaque essai coûte un appel ORS d'optimisation.
La vérification des délais est volontairement stricte : on compare la fin de la tournée à chaque heure promise,
alors que les premières livraisons arrivent plus tôt. On refuse donc parfois un regroupement qui serait passé, mais on ne promet jamais un retard.

## Cache

Le cache est la classe `Cache<T>` de la SharedLibrary : un dictionnaire en mémoire avec une durée de validité par entrée.
Une erreur n'est jamais mise en cache, la requête suivante refait l'appel.

| Donnée | Service | Durée | Pourquoi |
|---|---|---|---|
| Itinéraires ORS (`profil\|départ\|arrivée`) | RoutingService | 24 h | à pied et à vélo il n'y a pas de trafic, un trajet ne change pas dans la journée. Les mêmes trajets reviennent (devis puis consultation, trajet vélo entre deux stations) et l'offre gratuite ORS limite le nombre d'appels par jour |
| Contrats JCDecaux (villes) | JCDecauxProxyService | 24 h | la liste des villes ne change presque jamais |
| Stations JCDecaux (vélos et places) | JCDecauxProxyService | 60 s | la disponibilité change vite, mais un seul appel ramène toutes les stations de toutes les villes : 1 min de retard sur le nombre de vélos est acceptable pour choisir une station |

Volontairement **pas** en cache :

- la disponibilité des livreurs : relue à chaque devis, une valeur périmée donnerait un mauvais prix ;
- l'optimisation de tournée : le départ est la position actuelle du livreur, la même requête ne revient quasiment jamais ;
- le statut d'une livraison : `GetDeliveryStatus` relit toujours JobService et DriverService.

Pour éviter une information obsolète on joue sur la durée (courte pour ce qui bouge, longue pour ce qui est stable) ;
`Cache<T>.Invalidate(key)` permet de supprimer une entrée à la main si besoin.

## Nettoyage (scénario 6)

À la fin d'une livraison (`CompleteDelivery`) :

- `DeliveryCompleted` est publié sur le topic de la livraison, puis la mission passe `DELIVERED` ;
- la mission est **conservée** en base (prix, livreur, statut, heure promise) : c'est l'historique, utile pour la facturation, comme le devis accepté ;
- le livreur repasse `AVAILABLE` s'il n'a plus de mission en cours (s'il est passé `OFFLINE` entre temps on ne touche pas à son statut) ;
- le client de suivi supprime son abonnement durable quand il reçoit `DeliveryCompleted` ;
- le broker supprime les topics `polyveroo.delivery.tracking.*` sans abonné ni message depuis 24 h (politique ajoutée dans `docker/activemq/Dockerfile`) ;
- les positions et la mission ne sont plus modifiables : `UpdatePosition` et `ConfirmPickup` sont refusés.

QuoteService supprime aussi de sa base les devis expirés jamais acceptés à chaque nouveau devis.

## Relier PS7 à un client (PolyMiam)

`DeliveryRequest.Reference` (facultatif, 100 caractères max) est un identifiant du client, gardé avec le devis puis la mission.
PolyMiam y met l'id de la commande COO : la passerelle vérifie que la commande appartient à l'utilisateur au moment du devis.
La passerelle a un abonnement **durable** ActiveMQ (`polyveroo.delivery.tracking.>`, client `polymiam-gateway`) : pour chaque
`JobAccepted`, `DeliveryPickedUp` et `DeliveryCompleted`, elle relit la mission, prend sa référence et envoie les statuts au COO
(`ASSIGNED`, puis `AT_PICKUP`/`PICKED_UP`/`IN_TRANSIT`, puis `ARRIVED`/`DELIVERED`). Ça marche quel que soit le client qui fait
avancer la livraison, et ce qui est publié pendant un arrêt de la passerelle arrive à son redémarrage. Un message n'est acquitté
qu'une fois envoyé au COO.

## Limites connues

- annulation par le client dans les 5 s après le paiement (PolyMiam), PS7 refuse ensuite après la récupération (`JobService.CancelJob`, mission `CANCELLED`, livreur libéré),
  pas de réattribution d'une mission ;
- l'optimisation de tournée se fait à pied, le vélo n'est utilisé que pour le trajet simple pickup -> dropoff ;
- pas de migrations de base (`EnsureCreated`) : un changement du modèle demande de recréer la base ;
- le broker et les appels SOAP ne sont pas dans une même transaction : les consommateurs doivent accepter les doublons ;
- pas d'authentification des appelants, le projet tourne en local.

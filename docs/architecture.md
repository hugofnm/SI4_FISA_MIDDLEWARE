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
| ActiveMQ | 61616 (OpenWire seulement, console 8161) | Broker de messages (MoM), comptes `polyveroo` (publie) et `lecteur` (s'abonne) | | messages persistants |
| PostgreSQL 17 | 5432 (5433 avec `launch.py`, le COO prend 5432) | Base de données, une base par service | | volume Docker `postgres-data` |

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
| `polyveroo.delivery.tracking.<followId>` | `JobAccepted`, `PositionUpdated`, `DeliveryPickedUp`, `DeliveryCompleted`, `DeliveryFailed` | JobService puis TrackingService | TrackingClient (abonnement durable) et passerelle, qui relaie à la page de suivi PolyMiam (SSE) |

- Les messages sont du JSON (texte), persistants, avec le type d'événement dans `NMSType`.
- Le topic de suivi est propre à chaque livraison (scénario 4). Il est créé par ActiveMQ au premier message, publié par JobService à l'acceptation.
- L'abonnement de `TrackingClient` est **durable** : ce client déconnecté retrouve les positions publiées pendant son absence.
- Le broker n'accepte que des connexions authentifiées, et seulement en OpenWire (61616). On a enlevé de l'image les ports WebSocket, STOMP, AMQP et MQTT (`docker/activemq/Dockerfile` et `securite.xml`). Les droits sont donnés par topic : `polyveroo` (JobService, TrackingService) publie sur `polyveroo.>`, `lecteur` (passerelle, TrackingClient) peut seulement s'abonner. Personne d'autre ne peut écouter les livraisons ni publier de faux événements. Les mots de passe viennent de l'environnement du conteneur (`gateway/.env`, généré par `launch.py`).
- La page de suivi PolyMiam ne parle plus au broker. Elle ouvre `GET /api/suivi/{orderId}` sur la passerelle (Server-Sent Events). La passerelle vérifie la session et que la commande est à l'utilisateur, demande le `followId` au COO, et s'abonne au topic avec une session NMS par flux, sur une connexion partagée. Elle ne transmet que des événements filtrés : `etape` (`ACCEPTED`, `PICKED_UP`, `DELIVERED`, `FAILED`, sans id de livreur), et `position` seulement après la récupération du repas. Le flux se termine à la fin de la livraison, ou si le broker est coupé (le navigateur se reconnecte au bout de 2 s). Un commentaire est envoyé toutes les 15 s pour garder la connexion ouverte. Les positions déplacent directement le repère. À l'ouverture et à la reconnexion (événement `pret`), la page relit le COO pour rattraper la dernière position. Avant l'attribution d'un `followId`, ou si le suivi en direct est indisponible, elle interroge le COO toutes les 5 s ou 10 s respectivement.
- JobService enregistre ses événements dans la table `pending_events`, dans la même transaction que la mission, avant de les publier (outbox).
  Si le broker est arrêté ils restent en base et sont réessayés toutes les 5 s : une mission n'est jamais perdue, son événement part au retour du broker.
  Un événement peut donc être reçu deux fois, les consommateurs peuvent dédoublonner avec la propriété `EventId`.
- Avec le regroupement, un livreur peut avoir plusieurs livraisons en cours : `UpdatePosition` publie sa position sur le topic de chacune.

## Persistance (PostgreSQL)

Les services qui ont des données à garder les enregistrent dans PostgreSQL, avec EF Core (provider Npgsql) :

| Base | Service | Tables | Ce qui est gardé |
|---|---|---|---|
| `polyveroo_quotes` | QuoteService | `quotes` | devis (demande, prix, délai, distance, expiration) ; un devis accepté garde l'id de sa mission |
| `polyveroo_jobs` | JobService | `jobs`, `pending_events` | missions (demande, prix, distance, heure promise, heure de proposition aux livreurs, statut, motif d'un échec, livreur, followId) et événements pas encore publiés |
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
| 2. Acceptation du devis | `QuoteService.AcceptQuote(quoteId)` | JobService crée la mission (id, distance, prix, heure promise) et publie `NewDeliveryJob`. Rejouable : un devis déjà accepté renvoie la même mission. Le client attend l'acceptation par un livreur avec `JobService.GetJob(jobId)` ou en écoutant `JobAccepted` |
| 3. Consultation par un livreur | `JobService.GetPendingJobs()` puis `JobService.GetJobDetails(jobId, driverId)` | trajet le plus rapide (à pied ou vélo), tournée avec les missions en cours du livreur, missions en attente regroupables, respect des heures promises |
| 4. Acceptation par un livreur | `JobService.AcceptJob(jobId, driverId)` | recalcule la tournée du livreur et repousse à sa fin estimée les heures promises qu'elle ne tient plus, puis génère le `followId`, publie `JobAccepted` (topic global + topic de la livraison), passe le livreur `DELIVERING` |
| 5. Position du livreur | `TrackingService.UpdatePosition(followId, position)` (et `ConfirmPickup(followId)`) | met à jour le livreur dans DriverService, publie `PositionUpdated` (et `DeliveryPickedUp`) |
| 6. Fin et nettoyage | `TrackingService.CompleteDelivery(followId)` | publie `DeliveryCompleted`, mission `DELIVERED`, livreur remis `AVAILABLE` s'il n'a plus rien, voir [Nettoyage](#nettoyage-scénario-6) |
| Échec | `TrackingService.ReportFailure(followId, reason)` | publie `DeliveryFailed`, mission `FAILED` avec son motif (`CUSTOMER_UNAVAILABLE`, `DROPOFF_INACCESSIBLE`, `DRIVER_UNABLE`), jamais `DELIVERED` ; livreur libéré comme à la fin |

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
prix = (BasePrice + distanceKm × PricePerKilometer + ItemCount × PricePerItem + Weight × PricePerKilogram) × facteurUrgence
```

| Paramètre | Valeur | Justification |
|---|---|---|
| `BasePrice` | 3,00 € | prise en charge, même pour une petite course |
| `PricePerKilometer` | 1,20 € | la distance est celle de l'itinéraire réel (ORS), pas à vol d'oiseau |
| `PricePerItem` | 0,75 € | voir le choix du critère plus bas |
| `PricePerKilogram` | 1,00 € | un colis lourd fatigue plus le livreur à pied ou à vélo ; `Weight` (kg) vaut 0 si le client ne le connait pas |
| urgence | ×0,90 LOW, ×1 NORMAL, ×1,30 HIGH | une livraison urgente ne peut pas attendre un regroupement |

Délai annoncé = durée du trajet + 3 min de préparation + 1 min par article + 2 min si l'urgence n'est pas HIGH.
Sans heure demandée, ce délai donne l'**heure promise** de la mission (`DeliveryJob.Deadline`) à l'acceptation du devis ;
voir [Heure promise](#heure-promise-livraison-immédiate-ou-programmée) pour une heure demandée par le client.

Disponibilité des livreurs : le devis est **refusé** s'il n'y a aucun livreur en ligne (`AVAILABLE` ou `DELIVERING`) dans un rayon
de 10 km autour du restaurant (`Drivers:SearchRadiusMeters`). Un livreur `DELIVERING` compte car il peut regrouper la mission.
Au début on majorait le prix et le délai quand il y avait peu de livreurs (×1,30 / ×1,15, jusqu'à 20 min d'attente), mais sans
livreur du tout on promettait une heure intenable : on a préféré refuser et ne plus faire varier le prix selon le nombre de livreurs.

Critères choisis : le **nombre d'articles** et le **poids**. Le nombre d'articles est toujours connu et c'est ce qui remplit le sac
du livreur ; le poids est facultatif (0 par défaut) mais un repas lourd coûte plus à porter. Le COO l'estime selon la catégorie
des plats (`Ps7Places` dans son adaptateur PS7), avec les positions GPS du restaurant et du lieu de livraison.
Les valeurs sont dans `Polyveroo.QuoteService/appsettings.json`. Un devis reste valable 15 min et ne peut être accepté qu'une fois.

## Heure promise (livraison immédiate ou programmée)

Choix retenu : **PS7 reçoit l'heure promise par le client** (`DeliveryRequest.DeliverAt`, en UTC) et l'utilise de bout en bout,
plutôt que de laisser le COO déclencher la mission plus tard (le devis, valable 15 min, aurait expiré et son prix aurait pu changer).

- au devis, QuoteService refuse une heure plus proche que maintenant + délai estimé : PS7 ne promet jamais une heure qu'il ne peut pas tenir ;
- à l'acceptation, la mission prend cette heure comme `Deadline`, et n'est proposée aux livreurs (`GetPendingJobs`,
  `GetJobDetails`, `AcceptJob`) qu'à partir de `AvailableFrom = Deadline - 1 h 30` (`Job:OfferWindow`, ou le délai estimé s'il
  est plus long) : une livraison prévue dans 3 h n'est pas prise maintenant, alors que le premier créneau de PolyMiam
  (préparation + trajet, moins d'1 h 30) est proposé tout de suite ;
- sans `DeliverAt` (autre client de PS7), rien ne change : `Deadline = acceptation + délai estimé`, proposée tout de suite.

Côté PolyMiam l'heure choisie dans le COO est envoyée telle quelle (convertie en UTC), et le COO garde l'heure retenue
par PS7 (`estimatedArrivalTime`) : les deux restent égales pour une livraison immédiate comme programmée.

## Trajet le plus rapide et regroupement

**Pourquoi OpenRouteService.** ORS fournit les itinéraires à pied (`foot-walking`) et à vélo (`cycling-regular`) sur le vrai réseau de rues,
avec distance et durée, et une API d'optimisation de tournées (VROOM). Réécrire un calcul d'itinéraire n'apporterait rien au projet.
Le backend garde les décisions métier : choix à pied ou à vélo, ordre des livraisons, regroupement, respect des heures promises.
`JobDetails.Approach` est le trajet du livreur jusqu'au restaurant, calculé comme le trajet restaurant -> client
(`ComputeFastestRoute` : à pied, ou en Vélo'v si c'est plus rapide). Le client, lui, ne voit que le trajet restaurant -> chez lui (`GET /api/ps7/jobs/{jobId}/route`
dans la passerelle, réservé au client de la commande) et la position du livreur seulement après la récupération du repas.
`Route.Path` contient le tracé ORS (GeoJSON de chaque trajet, mis bout à bout pour une tournée) que l'espace livreur dessine
sur la carte ; il est vide quand on retombe sur le vol d'oiseau (ORS indisponible ou sans clé). Les clients SOAP qui reçoivent un
`Route` acceptent 4 Mo de réponse, les 64 Ko par défaut ne suffisent pas pour un trajet de 10 km.

**Trajet simple** (`RoutingService.ComputeFastestRoute`) : on compare la marche seule avec marche -> vélo JCDecaux -> marche
(station avec un vélo la plus proche du départ, station avec une place la plus proche de l'arrivée) et on garde le plus rapide.
Si ORS est indisponible (quota, panne, timeout) on retombe sur une estimation à vol d'oiseau × 1,3 à 5 km/h ou 15 km/h, pour ne pas bloquer les devis.

**Consultation d'une mission** (`JobService.GetJobDetails(jobId, driverId)`) :

1. le livreur doit être connu, pas `OFFLINE`, et avoir envoyé sa position ;
2. `Route` : trajet le plus rapide pickup -> dropoff (à pied ou vélo) ;
3. `Tour` : tournée depuis la position du livreur avec **ses missions en cours** + la mission consultée : ordre des arrêts
   optimisé par ORS (pickup avant dropoff pour chaque colis, un colis déjà récupéré n'a plus que son dropoff), puis chaque
   étape à pied ou en Vélo'v selon le plus rapide ;
4. `DeadlinesRespected` : la tournée doit se terminer avant l'heure promise de chacune de ses missions.
   C'est ce qui permet à un livreur déjà en livraison d'ajouter la mission seulement si les délais le permettent.
   Ce n'est qu'une information : `AcceptJob` accepte toujours, refait le calcul (position et missions en cours ont pu
   changer) et repousse l'heure promise (`Deadline`) des missions que la tournée ne tient plus à la fin estimée de la
   tournée. Le client la relit avec `GetJob` (PolyMiam : `estimatedArrivalTime`), PS7 ne le rappelle pas. Un verrou
   par livreur garde ce calcul juste quand il accepte deux missions en même temps (dans une instance de JobService) ;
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
| Stations JCDecaux (vélos et places) | JCDecauxProxyService | rechargées toutes les 60 s | seulement le contrat configuré (`lyon`), rechargé en tâche de fond (`StationsRefresher`) : l'API JCDecaux met parfois une minute à répondre, un calcul de trajet prend donc la dernière liste reçue sans l'attendre. En cas d'erreur l'ancienne liste est gardée. 1 min de retard sur le nombre de vélos est acceptable pour choisir une station |

Volontairement **pas** en cache :

- la disponibilité des livreurs : relue à chaque devis, une valeur périmée ferait accepter un devis que personne ne peut livrer ;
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

PS7 reste autonome : il ne connaît ni les classes ni la base du COO et ne l'appelle jamais. C'est **le COO qui initie
tous les échanges de livraison**, par la passerelle, qui les adapte en appels SOAP :

```mermaid
sequenceDiagram
    actor C as Client (navigateur)
    participant COO
    participant G as Passerelle (/api/service/ps7)
    participant Q as QuoteService
    participant J as JobService
    participant T as TrackingService
    C->>COO: POST /orders/{id}/delivery-quote
    COO->>G: POST /quotes (référence = commande, deliverAt)
    G->>Q: RequestQuote
    C->>COO: POST /orders/{id}/payment
    COO->>G: POST /quotes/{quoteId}/acceptance
    G->>Q: AcceptQuote (rejouable)
    loop toutes les 5 s et à chaque suivi
        COO->>G: GET /jobs/{jobId} puis /tracking/{followId}
        G->>J: GetJob
        G->>T: GetDeliveryStatus
    end
    C->>COO: POST /orders/{id}/cancellation
    COO->>G: POST /jobs/{jobId}/cancellation
    G->>J: CancelJob
```

- `/api/service/ps7/*` est un accès **de service à service**. Il n'y a pas de session navigateur : le COO demande à Keycloak un
  jeton OAuth2 `client_credentials` (client `polymiam-coo`, `ServiceTokenProvider` côté COO) et l'envoie en `Authorization: Bearer`.
  La passerelle le valide elle-même (`AddJwtBearer`) : signature avec la clé publique de Keycloak (JWKS), émetteur, audience
  `polymiam-gateway`, expiration et rôle `ps7-client`. Un jeton absent ou invalide donne 401, un jeton sans le rôle donne 403.
  Le COO garde son jeton jusqu'à 30 s avant son expiration (5 min), et en redemande un s'il reçoit un 401. Le client est seulement autorisé
  à faire des devis, des acceptations, des lectures et des annulations.
- `DeliveryRequest.Reference` (100 caractères max) garde l'id de la commande COO avec le devis puis la mission : la même
  référence, le même prix et le même délai se retrouvent dans les journaux du COO (`[livraison] devis ...`), de la passerelle
  (`TRACE coo (service) -> passerelle ...`) et de QuoteService (`Devis ... pour ...`).
- au paiement, le COO enregistre d'abord la livraison (`REQUESTED`), puis accepte le devis. Sans réponse, elle reste
  `REQUESTED` (jamais « acceptée » sans mission) et le COO réessaie ; `AcceptQuote` étant rejouable, une réponse perdue ne crée
  pas de 2e mission. Si PS7 ne répond toujours pas à l'heure promise, la commande est annulée et remboursée.
- le COO garde le `jobId` et le `followId` avec la livraison de la commande et relit l'état PS7 lui-même : acceptation par un
  livreur, récupération, fin, échec et son motif (qui décide du remboursement). Un appel raté ne change rien, l'état réel est
  relu au passage suivant. Il n'y a **aucun rappel HTTP de la passerelle vers le COO** pour la livraison. La passerelle n'appelle
  le COO que pour les comptes, le contrôle d'accès et, en lecture, le `followId` d'une commande pour le suivi en direct.
- l'annulation est demandée au COO, qui annule d'abord la mission PS7 : la commande n'est remboursée que si PS7 confirme, refusée
  si le repas est déjà récupéré, et terminée au passage suivant si PS7 ne répondait pas.
- le navigateur parle à PS7, par la passerelle, pour le tracé restaurant -> client, et reçoit les événements de la page de suivi par la passerelle (SSE), jamais directement du broker. L'espace livreur reste un client
  de PS7 à part entière (`/api/ps7/driver`).

## Limites connues

- annulation par le client dans les 5 s après le paiement (PolyMiam), PS7 refuse ensuite après la récupération (`JobService.CancelJob`, mission `CANCELLED`, livreur libéré),
  pas de réattribution d'une mission ni d'une mission en échec ;
- le verrou de `AcceptJob` est dans le processus : avec plusieurs instances de JobService, deux acceptations simultanées
  par le même livreur sur deux instances ne seraient pas sérialisées ;
- l'heure repoussée est la fin de toute la tournée, pour chaque mission en retard (Route n'a pas les heures de passage) :
  plus tardive que nécessaire pour une mission livrée en premier ;
- l'ordre de la tournée est optimisé à pied ; chaque étape passe ensuite en Vélo'v si c'est plus rapide ;
- pas de migrations de base (`EnsureCreated`) : un changement du modèle demande de recréer la base ;
- le broker et les appels SOAP ne sont pas dans une même transaction : les consommateurs doivent accepter les doublons ;
- les services PS7 (SOAP) n'authentifient pas leurs appelants : ils n'écoutent que sur `localhost`, et seule la passerelle les expose ;
- la session est fermée si Keycloak ne répond pas au moment de la renouveler (toutes les 5 min) : on a préféré échouer en sécurité
  plutôt que garder une session qu'on ne peut plus vérifier ;
- les limites de débit sont gardées en mémoire, chaque instance de la passerelle a donc ses propres compteurs.

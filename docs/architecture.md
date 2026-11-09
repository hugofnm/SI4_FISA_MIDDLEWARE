# Architecture de Polyveroo

Ce document regroupe les choix de conception demandés par le sujet ([consignes](Polyveroo-consignes.md), section 6) :
découpage des services, messagerie, politique tarifaire, trajets et regroupement, cache et nettoyage.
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
```

Tous les services sont des serveurs SOAP CoreWCF auto-hébergés (ASP.NET Core + `BasicHttpBinding`), un rôle par service.
Les contrats (`[ServiceContract]`), les objets échangés et les événements sont dans `Polyveroo.SharedLibrary`, référencée par tous.

| Service | Port | Rôle | Appelle | Données conservées |
|---|---|---|---|---|
| QuoteService | 5001 | Devis : prix et délai, acceptation | Routing, Driver, Job | devis en mémoire pendant 15 min |
| JobService | 5002 | Missions : création, consultation, acceptation, récupération du colis, fin | Driver, Routing, ActiveMQ | `data/jobs.json` (missions + événements pas encore publiés) |
| DriverService | 5003 | Livreurs : CRUD, statut, position, livreurs disponibles autour d'un point | aucun | mémoire |
| TrackingService | 5004 | Suivi : position, colis récupéré, fin de livraison, statut courant | Job, Driver, ActiveMQ | aucune (relit Job et Driver) |
| JCDecauxProxyService | 5034 | Stations JCDecaux, station la plus proche avec vélo ou place libre | API JCDecaux | cache |
| RoutingService | 5081 | Itinéraires à pied et à vélo JCDecaux, tournées groupées | ORS, proxy JCDecaux | cache |
| ActiveMQ | 61616 (console 8161) | Broker de messages (MoM) | | messages persistants |

Pourquoi ce découpage :

- chaque service correspond à une question métier : combien ça coûte (Quote), qui livre quoi (Job), où sont les livreurs (Driver),
  où en est ma livraison (Tracking), par où passer (Routing), où sont les vélos (proxy JCDecaux).
- RoutingService et DriverService sont utilisés par plusieurs services, les mettre à part évite de dupliquer les appels ORS et les règles de disponibilité.
- le proxy JCDecaux isole la clé API JCDecaux et son cache. Il n'appelle jamais RoutingService pour ne pas créer de cycle.
- il n'y a pas de dépendance circulaire : Quote -> Job -> Driver / Routing -> proxy, et Tracking -> Job / Driver.
- JobService est le seul à modifier une mission, TrackingService passe par lui pour changer son statut.

## Messagerie (ActiveMQ)

Le broker est ActiveMQ Classic, lancé avec Docker (`Polyveroo/Polyveroo.Broker`). On utilise des **topics** :
une nouvelle mission doit arriver à tous les livreurs, et une livraison peut être suivie par plusieurs écrans.

| Topic | Événement(s) | Publié par | Reçu par |
|---|---|---|---|
| `polyveroo.delivery.jobs.new` | `NewDeliveryJob { JobId }` | JobService, à la création de la mission | les livreurs (`TrackingClient -- --drivers`) |
| `polyveroo.delivery.jobs.accepted` | `JobAccepted { JobId, DriverId, FollowId }` | JobService, à l'acceptation | le client qui attend sa mission (`TrackingClient -- --job <jobId>`) |
| `polyveroo.delivery.tracking.<followId>` | `JobAccepted`, `PositionUpdated`, `DeliveryPickedUp`, `DeliveryCompleted` | JobService puis TrackingService | le client de suivi (abonnement durable) |

- Les messages sont du JSON (texte), persistants, avec le type d'événement dans `NMSType`.
- Le topic de suivi est propre à chaque livraison (scénario 4). Il est créé par ActiveMQ au premier message, publié par JobService à l'acceptation.
- L'abonnement de suivi est **durable** : un client déconnecté retrouve les positions publiées pendant son absence.
- JobService enregistre ses événements dans `jobs.json` avant de les publier (outbox) et réessaie toutes les 5 s si le broker est arrêté.
  Un événement peut donc être reçu deux fois, les consommateurs peuvent dédoublonner avec la propriété `EventId`.
- Avec le regroupement, un livreur peut avoir plusieurs livraisons en cours : `UpdatePosition` publie sa position sur le topic de chacune.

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
prix = (BasePrice + distanceKm × PricePerKilometer + ItemCount × PricePerItem) × facteurDisponibilité × facteurUrgence
```

| Paramètre | Valeur | Justification |
|---|---|---|
| `BasePrice` | 3,00 € | prise en charge, même pour une petite course |
| `PricePerKilometer` | 1,20 € | la distance est celle de l'itinéraire réel (ORS), pas à vol d'oiseau |
| `PricePerItem` | 0,75 € | voir le choix du critère plus bas |
| disponibilité | ×1,30 si aucun livreur, ×1,15 pour 1 ou 2, ×1 sinon | quand il y a peu de livreurs dans un rayon de 10 km, la course est plus chère et plus longue |
| urgence | ×0,90 LOW, ×1 NORMAL, ×1,30 HIGH | une livraison urgente ne peut pas attendre un regroupement |

Délai annoncé = durée du trajet + attente d'un livreur (20 min si aucun, 5 min pour 1 ou 2) + 3 min de préparation + 1 min par article
+ 2 min si l'urgence n'est pas HIGH. Ce délai devient l'**heure promise** de la mission (`DeliveryJob.Deadline`) à l'acceptation du devis.

Critère choisi : le **nombre d'articles**. Le client le connaît toujours, alors qu'il ne sait pas peser ou mesurer son colis.
À pied ou à vélo un livreur porte un sac, le nombre d'objets est donc ce qui limite le plus une tournée.
Les valeurs sont dans `Polyveroo.QuoteService/appsettings.json`. Un devis reste valable 15 min et ne peut être accepté qu'une fois.

## Trajet le plus rapide et regroupement

**Pourquoi OpenRouteService.** ORS fournit les itinéraires à pied (`foot-walking`) et à vélo (`cycling-regular`) sur le vrai réseau de rues,
avec distance et durée, et une API d'optimisation de tournées (VROOM). Réécrire un calcul d'itinéraire n'apporterait rien au projet.
Le backend garde les décisions métier : choix à pied ou à vélo, ordre des livraisons, regroupement, respect des heures promises.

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
- la mission est **conservée** dans `jobs.json` (prix, livreur, statut) : c'est l'historique, utile pour la facturation ;
- le livreur repasse `AVAILABLE` s'il n'a plus de mission en cours (s'il est passé `OFFLINE` entre temps on ne touche pas à son statut) ;
- le client de suivi supprime son abonnement durable quand il reçoit `DeliveryCompleted` ;
- le broker supprime les topics `polyveroo.delivery.tracking.*` sans abonné ni message depuis 24 h (politique ajoutée dans `activemq/Dockerfile`) ;
- les positions et la mission ne sont plus modifiables : `UpdatePosition` et `ConfirmPickup` sont refusés.

QuoteService supprime aussi de sa mémoire les devis expirés à chaque nouveau devis.

## Limites connues

- pas d'annulation ni de réattribution d'une mission (le statut `CANCELLED` existe mais n'est pas utilisé) ;
- l'optimisation de tournée se fait à pied, le vélo n'est utilisé que pour le trajet simple pickup -> dropoff ;
- DriverService et QuoteService gardent leurs données en mémoire, un redémarrage les efface ;
- le broker et les appels SOAP ne sont pas dans une même transaction : les consommateurs doivent accepter les doublons ;
- pas d'authentification des appelants, le projet tourne en local.

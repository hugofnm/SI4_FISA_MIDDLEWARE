# JobService

Service CoreWCF accessible sur `http://localhost:5002/JobService.svc` (`?wsdl` pour le contrat).
Il gère les missions de livraison, de la création (devis accepté) à la fin.

| Opération | Appelée par | Rôle |
|---|---|---|
| `CreateJob(quote)` | QuoteService | crée la mission (prix, distance, heure promise = maintenant + `EstimatedTime`) et publie `NewDeliveryJob` |
| `GetJob(jobId)` | client | relire sa mission, le `FollowId` apparaît quand un livreur l'a acceptée |
| `GetPendingJobs()` | livreur | missions en attente |
| `GetJobDetails(jobId, driverId)` | livreur | trajet le plus rapide, tournée avec ses missions en cours, missions regroupables, respect des heures promises |
| `AcceptJob(jobId, driverId)` | livreur | génère le `followId`, publie `JobAccepted`, passe le livreur `DELIVERING` |
| `GetJobByFollowId(followId)`, `GetDriverJobs(driverId)` | TrackingService | retrouver une mission et les missions en cours d'un livreur |
| `PickUpJob(followId)`, `CompleteJob(followId)` | TrackingService | colis récupéré (`PICKED_UP`), livraison terminée (`DELIVERED`, livreur remis `AVAILABLE` s'il n'a plus rien) |

Le calcul de `GetJobDetails` et le regroupement sont expliqués dans [docs/architecture.md](../../docs/architecture.md#trajet-le-plus-rapide-et-regroupement).
JobService appelle DriverService (livreur existant, pas `OFFLINE`, position) et RoutingService (trajets et tournées) :
il faut les lancer aussi, le launcher `Polyveroo` démarre tout.

## Persistance

Les missions sont dans PostgreSQL, base `polyveroo_jobs` (chaîne de connexion `ConnectionStrings:Jobs`), créée avec ses tables
au premier démarrage (`docker compose up -d` dans `Polyveroo` avant) :

- `jobs` : une ligne par mission, la demande et ses positions sont des colonnes (`Request_Pickup_Latitude`...), statuts en texte.
  Une mission livrée reste en base (historique).
- `pending_events` : les événements à publier sur ActiveMQ (outbox).

`Status` est un jeton de concurrence : si deux livreurs acceptent la même mission en même temps (même avec deux instances
de JobService), le second reçoit une erreur au lieu d'écraser le premier.

## Configuration (`appsettings.json`, section `Job`)

| Clé | Défaut | Rôle |
|---|---|---|
| `BrokerUrl` | `tcp://localhost:61616` | ActiveMQ (`BrokerUsername` / `BrokerPassword` hors du dépôt si besoin) |
| `DriverServiceUrl`, `RoutingServiceUrl` | ports 5003 et 5081 | services appelés |
| `GroupingRadiusMeters` | 1000 | distance max entre deux pickups pour proposer un regroupement |
| `MaxGroupedJobs` | 2 | nombre max de missions testées pour le regroupement (un appel ORS chacune) |

Les événements sont écrits dans `pending_events` dans la même transaction que la mission, puis publiés ; si ActiveMQ
est arrêté ils restent en base et sont réessayés toutes les 5 s et au redémarrage, les missions continuent de fonctionner.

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

## Configuration (`appsettings.json`, section `Job`)

| Clé | Défaut | Rôle |
|---|---|---|
| `StoragePath` | `data/jobs.json` | missions et événements pas encore publiés |
| `BrokerUrl` | `tcp://localhost:61616` | ActiveMQ (`BrokerUsername` / `BrokerPassword` hors du dépôt si besoin) |
| `DriverServiceUrl`, `RoutingServiceUrl` | ports 5003 et 5081 | services appelés |
| `GroupingRadiusMeters` | 1000 | distance max entre deux pickups pour proposer un regroupement |
| `MaxGroupedJobs` | 2 | nombre max de missions testées pour le regroupement (un appel ORS chacune) |

Les événements sont d'abord écrits dans `jobs.json` puis publiés ; si ActiveMQ est arrêté ils sont réessayés toutes les 5 s
et au redémarrage, les missions continuent de fonctionner. Le dossier `data/` est ignoré par git.

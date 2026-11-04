# TrackingService

Service SOAP CoreWCF : `http://localhost:5004/TrackingService.svc` ; contrat : `http://localhost:5004/TrackingService.svc?wsdl`.

## Démarrage

Depuis le dossier `Polyveroo`, démarrer Docker Desktop puis le broker ActiveMQ Classic :

```powershell
docker compose up -d
```

Dans Visual Studio, lancer le profil **Polyveroo - tous les services**. JobService et DriverService doivent aussi être lancés. Arrêter le broker avec `docker compose stop` ; les données du broker restent dans le volume Docker. Le broker de développement écoute uniquement sur la machine locale. Les réglages des adresses sont dans `appsettings.json` ; en cas d'authentification, configurer `Tracking:BrokerUsername` et `Tracking:BrokerPassword` hors du dépôt, par exemple avec les variables d'environnement `Tracking__BrokerUsername` et `Tracking__BrokerPassword`.

## Fonctionnement

1. Créer une mission via JobService puis l'accepter avec un identifiant de livreur **existant**. `CreateJob` publie `NewDeliveryJob` sur `polyveroo.delivery.jobs.new`. `AcceptJob` renvoie le `followId` et publie `JobAccepted` sur `polyveroo.delivery.jobs.accepted`.
2. `UpdatePosition(followId, position)` vérifie la position et l'état de la mission, met à jour le livreur dans DriverService et publie `PositionUpdated`.
3. `CompleteDelivery(followId)` publie `DeliveryCompleted` puis marque la mission `DELIVERED`. Une nouvelle demande de fin réussit sans republier ; une mise à jour de position ultérieure est refusée.
4. `GetDeliveryStatus(followId)` renvoie l'identifiant de suivi, le statut actuel de la mission et la position actuelle de son livreur. Cette lecture utilise JobService et DriverService, sans nécessiter le broker ni la réception préalable des événements. Un identifiant vide ou inconnu, ou un livreur manquant, produit une erreur SOAP.

Les messages sont des textes JSON persistants, avec la propriété NMS `NMSType` égale à `PositionUpdated` ou `DeliveryCompleted`. Le topic est `polyveroo.delivery.tracking.<followId>` (GUID au format standard). Un client console fourni dans `Polyveroo.TrackingClient` s'y abonne de manière durable. Après `AcceptJob`, le lancer avant la première position :

```powershell
dotnet run --project Polyveroo/Polyveroo.TrackingClient -- <followId>
```

L'identifiant d'abonné optionnel permet à plusieurs clients de suivre la même livraison : `-- <followId> <subscriberId>`. Réutiliser le même identifiant pour retrouver les messages reçus durant une déconnexion. Configurer `POLYVEROO_BROKER_URL`, `POLYVEROO_BROKER_USERNAME` et `POLYVEROO_BROKER_PASSWORD` si nécessaire. Exemple de corps :

```json
{"FollowId":"11111111-1111-1111-1111-111111111111","Position":{"Latitude":43.7,"Longitude":7.2,"Name":null}}
```

Les connexions et producteurs sont fermés après chaque publication. Le topic n'est pas supprimé automatiquement : le supprimer immédiatement pourrait empêcher les abonnés de recevoir l'événement de fin. Sa suppression et celle des abonnements durables doivent être coordonnées avec les consommateurs.

## Limites actuelles

- JobService conserve missions, statuts et événements en attente dans `Polyveroo.JobService/data/jobs.json` (chemin configurable par `Job:StoragePath`). Le fichier est remplacé atomiquement après chaque modification ; conserver ce répertoire lors d'un déploiement. Les événements sont réessayés toutes les cinq secondes et au redémarrage. Les consommateurs doivent ignorer les doublons grâce à la propriété NMS `EventId`, car une publication peut réussir avant que sa suppression de la file locale ne soit sauvegardée. JobService ne vérifie pas encore le livreur au moment de l'acceptation ; utiliser un livreur existant.
- Le broker et les appels SOAP ne forment pas une transaction commune. Si la publication de fin réussit mais que l'appel à JobService échoue, une nouvelle tentative peut publier deux événements de fin ; les consommateurs doivent être idempotents. Si la publication d'une position échoue, la position du livreur peut déjà avoir été modifiée ; l'appel retourne une erreur et peut être retenté.
- La synchronisation des mises à jour s'applique à une seule instance de TrackingService. Le service n'authentifie pas les appelants ; il est destiné au développement local.
- La position retournée est celle du livreur au moment de la lecture, et non un historique propre à la livraison : elle peut évoluer après la fin si le livreur effectue une autre mission. DriverService conserve actuellement ses livreurs en mémoire : un redémarrage ou une suppression peut rendre leur position indisponible. Le statut et la position proviennent de deux services distincts et ne constituent pas un instantané transactionnel.
- Le client de suivi doit être démarré après obtention du `followId` et avant la première mise à jour ; un topic ne conserve pas les messages publiés avant la création de l'abonnement durable. Les abonnements durables ne sont pas supprimés automatiquement. Le statut du livreur n'est pas automatiquement changé en fin de mission, car les règles de regroupement de missions restent à définir.

## Tests

Depuis la racine du dépôt :

```powershell
dotnet test Polyveroo/Polyveroo.TrackingService.Tests
```

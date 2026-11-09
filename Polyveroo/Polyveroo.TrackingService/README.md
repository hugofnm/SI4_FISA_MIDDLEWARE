# TrackingService

Service SOAP CoreWCF : `http://localhost:5004/TrackingService.svc` ; contrat : `http://localhost:5004/TrackingService.svc?wsdl`.

## Démarrage

Depuis le dossier `Polyveroo`, démarrer Docker Desktop puis ActiveMQ Classic et PostgreSQL :

```powershell
docker compose up -d
```

Après une modification du fichier `docker/activemq/Dockerfile`, reconstruire l'image avec `docker compose up -d --build`.

Dans Visual Studio, lancer le profil **Polyveroo - tous les services**. JobService et DriverService doivent aussi être lancés. Arrêter le broker avec `docker compose stop` ; les données du broker restent dans le volume Docker. Le broker de développement écoute uniquement sur la machine locale. Les réglages des adresses sont dans `appsettings.json` ; en cas d'authentification, configurer `Tracking:BrokerUsername` et `Tracking:BrokerPassword` hors du dépôt, par exemple avec les variables d'environnement `Tracking__BrokerUsername` et `Tracking__BrokerPassword`.

## Fonctionnement

1. Créer une mission via JobService puis l'accepter avec un livreur existant et pas `OFFLINE` (JobService le vérifie auprès de DriverService). `CreateJob` publie `NewDeliveryJob` sur `polyveroo.delivery.jobs.new`. `AcceptJob` renvoie le `followId`, publie `JobAccepted` sur `polyveroo.delivery.jobs.accepted` et sur le topic de la livraison (ce qui le crée), puis passe le livreur `DELIVERING`.
2. `UpdatePosition(followId, position)` vérifie la position et l'état de la mission, met à jour le livreur dans DriverService et publie `PositionUpdated`. Si le livreur a d'autres livraisons en cours (regroupement), la position est publiée sur le topic de chacune.
3. `ConfirmPickup(followId)` publie `DeliveryPickedUp` puis passe la mission `PICKED_UP` (colis récupéré). Un second appel ne republie rien.
4. `CompleteDelivery(followId)` publie `DeliveryCompleted` puis marque la mission `DELIVERED` ; JobService remet le livreur `AVAILABLE` s'il n'a plus de mission en cours. Une nouvelle demande de fin réussit sans republier ; une mise à jour de position ultérieure est refusée.
5. `GetDeliveryStatus(followId)` renvoie l'identifiant de suivi, le statut actuel de la mission et la position actuelle de son livreur. Cette lecture utilise JobService et DriverService, sans nécessiter le broker ni la réception préalable des événements. Un identifiant vide ou inconnu, ou un livreur manquant, produit une erreur SOAP.

Les messages sont des textes JSON persistants, avec la propriété NMS `NMSType` égale à `JobAccepted`, `PositionUpdated`, `DeliveryPickedUp` ou `DeliveryCompleted`. Le topic est `polyveroo.delivery.tracking.<followId>` (GUID au format standard). Un client console fourni dans `Polyveroo.TrackingClient` s'y abonne de manière durable. Après `AcceptJob`, le lancer avant la première position :

```powershell
dotnet run --project Polyveroo/Polyveroo.TrackingClient -- <followId>
```

Si le client est lancé avant l'acceptation, `-- --job <jobId>` attend le `JobAccepted` de la mission sur `polyveroo.delivery.jobs.accepted` puis suit la livraison (scénario 2). `-- --drivers` affiche les `NewDeliveryJob`, comme le recevrait l'application des livreurs.

L'identifiant d'abonné optionnel permet à plusieurs clients de suivre la même livraison : `-- <followId> <subscriberId>`. Réutiliser le même identifiant pour retrouver les messages reçus durant une déconnexion. Configurer `POLYVEROO_BROKER_URL`, `POLYVEROO_BROKER_USERNAME` et `POLYVEROO_BROKER_PASSWORD` si nécessaire. Exemple de corps :

```json
{"FollowId":"11111111-1111-1111-1111-111111111111","Position":{"Latitude":43.7,"Longitude":7.2,"Name":null}}
```

Les connexions et producteurs sont fermés après chaque publication. Après réception de `DeliveryCompleted`, le client ferme son consommateur puis supprime son abonnement durable. S'il est interrompu avant la fin, l'abonnement reste disponible pour une reconnexion ; en cas d'échec de la désinscription, la fin non acquittée peut être reçue à nouveau.

La configuration ActiveMQ supprime les topics de suivi inactifs après 24 heures, avec une vérification toutes les minutes. Un topic est inactif s'il n'a plus de consommateur ni de message en attente. La purge est limitée à `polyveroo.delivery.tracking.>` et ne supprime pas immédiatement les messages de fin destinés aux abonnés durables. Un abonnement durable abandonné sans recevoir la fin peut rester indéfiniment : il doit être supprimé par son client ou par un administrateur. Une suppression automatique après un délai de déconnexion pourrait faire perdre des messages à un client légitimement absent.

## Limites actuelles

- JobService conserve missions, statuts et événements en attente dans PostgreSQL (base `polyveroo_jobs`), la mission et ses événements dans la même transaction. Les événements sont réessayés toutes les cinq secondes et au redémarrage. Les consommateurs doivent ignorer les doublons grâce à la propriété NMS `EventId`, car une publication peut réussir avant que sa suppression de la table `pending_events` ne soit enregistrée.
- Le broker et les appels SOAP ne forment pas une transaction commune. Si la publication de fin réussit mais que l'appel à JobService échoue, une nouvelle tentative peut publier deux événements de fin ; les consommateurs doivent être idempotents. Si la publication d'une position échoue, la position du livreur peut déjà avoir été modifiée ; l'appel retourne une erreur et peut être retenté.
- Les mises à jour sont synchronisées par livreur : les positions et la fin des livraisons d'un même livreur passent l'une après l'autre (pas de position publiée après `DeliveryCompleted`), deux livreurs différents ne s'attendent pas. Cette synchronisation s'applique à une seule instance de TrackingService. Le service n'authentifie pas les appelants ; il est destiné au développement local.
- La position retournée est celle du livreur au moment de la lecture, et non un historique propre à la livraison : elle peut évoluer après la fin si le livreur effectue une autre mission. Les livreurs sont dans PostgreSQL (base `polyveroo_drivers`) : leur position survit à un redémarrage, mais une suppression du livreur la rend indisponible. Le statut et la position proviennent de deux services distincts et ne constituent pas un instantané transactionnel.
- Le client de suivi doit être démarré après obtention du `followId` et avant la première mise à jour ; un topic ne conserve pas les messages publiés avant la création de l'abonnement durable. Le statut courant peut être consulté avec `GetDeliveryStatus`.

## Tests

Depuis la racine du dépôt :

```powershell
dotnet test Polyveroo/Polyveroo.TrackingService.Tests
```

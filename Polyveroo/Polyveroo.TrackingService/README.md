# TrackingService

Service SOAP CoreWCF : `http://localhost:5004/TrackingService.svc` ; contrat : `http://localhost:5004/TrackingService.svc?wsdl`.

## Démarrage

Depuis le dossier `Polyveroo`, démarrer Docker Desktop puis le broker ActiveMQ Classic :

```powershell
docker compose up -d
```

Dans Visual Studio, lancer le profil **Polyveroo - tous les services**. JobService et DriverService doivent aussi être lancés. Arrêter le broker avec `docker compose stop` ; les données du broker restent dans le volume Docker. Le broker de développement écoute uniquement sur la machine locale. Les réglages des adresses sont dans `appsettings.json` ; en cas d'authentification, configurer `Tracking:BrokerUsername` et `Tracking:BrokerPassword` hors du dépôt, par exemple avec les variables d'environnement `Tracking__BrokerUsername` et `Tracking__BrokerPassword`.

## Fonctionnement

1. Créer une mission via JobService puis l'accepter avec un identifiant de livreur **existant**. `AcceptJob` renvoie le `followId`.
2. `UpdatePosition(followId, position)` vérifie la position et l'état de la mission, met à jour le livreur dans DriverService et publie `PositionUpdated`.
3. `CompleteDelivery(followId)` publie `DeliveryCompleted` puis marque la mission `DELIVERED`. Une nouvelle demande de fin réussit sans republier ; une mise à jour de position ultérieure est refusée.

Les messages sont des textes JSON persistants, avec la propriété NMS `NMSType` égale à `PositionUpdated` ou `DeliveryCompleted`. Le topic est `polyveroo.delivery.tracking.<followId>` (GUID au format standard). Un client doit s'y abonner pour les recevoir ; utiliser un abonnement durable si les messages doivent être conservés pendant sa déconnexion. Exemple de corps :

```json
{"FollowId":"11111111-1111-1111-1111-111111111111","Position":{"Latitude":43.7,"Longitude":7.2,"Name":null}}
```

Les connexions et producteurs sont fermés après chaque publication. Le topic n'est pas supprimé automatiquement : le supprimer immédiatement pourrait empêcher les abonnés de recevoir l'événement de fin. Sa suppression et celle des abonnements durables doivent être coordonnées avec les consommateurs.

## Limites actuelles

- JobService garde ses missions en mémoire : un redémarrage efface les identifiants de suivi. Il ne vérifie pas encore le livreur au moment de l'acceptation ; utiliser un livreur existant.
- Le broker et les appels SOAP ne forment pas une transaction commune. Si la publication de fin réussit mais que l'appel à JobService échoue, une nouvelle tentative peut publier deux événements de fin ; les consommateurs doivent être idempotents. Si la publication d'une position échoue, la position du livreur peut déjà avoir été modifiée ; l'appel retourne une erreur et peut être retenté.
- La synchronisation des mises à jour s'applique à une seule instance de TrackingService. Le service n'authentifie pas les appelants ; il est destiné au développement local.
- JobService ne publie pas encore `NewDeliveryJob` ni `JobAccepted` et la création des abonnements côté client reste à intégrer. Le statut du livreur n'est pas automatiquement changé en fin de mission, car les règles de regroupement de missions restent à définir.

## Tests

Depuis la racine du dépôt :

```powershell
dotnet test Polyveroo/Polyveroo.TrackingService.Tests
```

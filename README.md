# PolyMiam × Polyveroo : rapport du projet PS7 (Middleware SI4 FISA)

Ce dépôt contient **Polyveroo**, le service de livraison demandé par le sujet PS7 (6 services SOAP CoreWCF, ActiveMQ, PostgreSQL),
et ce qui le relie à **PolyMiam**, notre plateforme de commande de repas du campus réalisée en COO (backend Java STEATS,
[dépôt séparé](https://github.com/PNS-Conception/coo-si4-26-27-coo-steats-group-2)) : une **passerelle** (point d'entrée unique, Keycloak) et le **front** web.

Ce README est le rapport. Les détails et justifications plus longs sont dans [docs/architecture.md](docs/architecture.md),
le sujet dans [docs/Polyveroo-consignes.md](docs/Polyveroo-consignes.md), le fonctionnement de Git et de la CI dans [CONTRIBUTING.md](CONTRIBUTING.md).

**Sommaire** : [Équipe](#équipe) · [Lancer le projet](#lancer-le-projet) · [Tests](#tests) · [Documentation des API](#documentation-des-api) ·
[Démo pas à pas](#démo-pas-à-pas) · [Fonctionnalités](#fonctionnalités) · [Architecture backend](#architecture-backend) ·
[Architecture frontend](#architecture-frontend) · [Limites et suite](#limites-connues-et-prochaines-étapes)

---

## Équipe

Équipe A (projet **PolyMiam**, service de livraison **Polyveroo**) :

| Membre | Rôle | Responsabilités |
|---|---|---|
| Luc BERNACKI | PO | besoins fonctionnels, documents d'analyse et de conception, cohérence des fonctionnalités |
| Tom ABERT--SIFFERLEN | QA | tests, contrôle du code, validation du comportement des fonctionnalités |
| Hugo MELEIRO | Ops | dépôt Git, branches, pull requests, CI/CD, scripts de lancement |
| Swann WILLIAME-NEURANTER | EIM | intégration des services externes (livraison, paiement, IA), données échangées, pannes et indisponibilités |
| Raphaël GOURE | SA | architecture globale, découpage en composants, flux de données, choix techniques |

---

## Lancer le projet

### Prérequis

| Pour | Outils |
|---|---|
| PS7 seul (Polyveroo) | SDK **.NET 10**, **Docker** (ActiveMQ et PostgreSQL) |
| PolyMiam complet (front + passerelle + COO) | en plus : **JDK 21**, **Maven 3.9+**, **Python 3.8+**, et le dépôt du COO cloné **à côté** de celui-ci (`../coo-si4-26-27-coo-steats-group-2`) |
| Tests du front | **Node 18+** (aucun paquet à installer) |
| Trajets réels et Vélo'v (facultatif) | une clé OpenRouteService et une clé JCDecaux, voir [Clés API](#clés-api-facultatif) |

Sans clé API tout fonctionne : les trajets sont alors estimés à vol d'oiseau (voir [RoutingService](#routingservice-5081)).

### PolyMiam complet : front + back (recommandé)

Un seul script lance tout : Docker (ActiveMQ, PostgreSQL de Polyveroo et du COO, Keycloak), les 6 services PS7, le COO, le front et la passerelle.

```bash
./gateway/launch.py start
```

```bash
./gateway/launch.py reset
./gateway/launch.py start
```

```bash
./gateway/launch.py stop
```

- `start` compile puis lance tout en arrière-plan, journaux dans `gateway/logs/`. `reset` demande confirmation, arrête tout et efface toutes les bases (volumes Docker) ; les données de démo sont recréées au `start` suivant.
- `./gateway/launch.py trace` affiche chaque appel de bout en bout : page du front -> passerelle -> COO / PS7 / Keycloak.
- `./gateway/launch.py status` montre ce qui tourne.
- Le script transmet son environnement aux services, ce qui permet deux options de démo :
  `Gateway__LivreurAuto=true ./gateway/launch.py start` (un livreur automatique accepte et livre chaque commande) et
  `POLYMIAM_DEMO_ECHECS=true ./gateway/launch.py start` (le COO démarre avec des livraisons passées juste sous le seuil d'alerte A3*).

| Adresse | Quoi |
|---|---|
| http://localhost:8080 | le site (tout passe par la passerelle) |
| http://localhost:8080/pages/livreur/ | espace livreur (comptes `leo`, `ines`) |
| http://localhost:8080/pages/campus/ | espace campus (compte `admin-campus`) |
| http://localhost:8180 | Keycloak (admin : `KC_ADMIN_PASSWORD` dans `gateway/.env`) |
| http://localhost:8161 | console ActiveMQ (identifiants par défaut de l'image `apache/activemq`) |

Comptes de test : `alice`, `bob`, `chloe` (clients), `resto` (restaurateur), `admin-campus`, `leo`, `ines` (livreurs).
Leur mot de passe commun (`POLYMIAM_TEST_PASSWORD`) est dans `gateway/.env`, généré au premier lancement et jamais commité.

### PS7 seul, depuis un terminal

```bash
cd Polyveroo && docker compose up -d && cd ..
```

```bash
dotnet run --project Polyveroo/Polyveroo
```

- `docker compose up -d` lance ActiveMQ (OpenWire 61616, WebSocket/STOMP 61614, console 8161) et PostgreSQL 17 (5432), seulement sur la machine locale.
  Chaque service crée sa base et ses tables au premier démarrage. `docker compose down -v` efface les données.
  Après une mise à jour du dépôt, `docker compose up -d --build` pour activer le connecteur WebSocket sur un broker existant.
- Le projet `Polyveroo` est un launcher : il démarre les 6 services dans le même terminal, avec le nom du service devant chaque ligne. Ctrl+C arrête tout.
- Les contrats sont visibles sur `http://localhost:<port>/<Service>.svc?wsdl` (ports dans [Architecture backend](#architecture-backend)).

### PS7 seul, dans Visual Studio

1. Ouvrir `Polyveroo/Polyveroo.slnx` (Visual Studio 2026, charge de travail **Développement ASP.NET et web**, SDK .NET 10).
2. Lancer `docker compose up -d` depuis le dossier `Polyveroo`.
3. Choisir le profil **Polyveroo - tous les services** puis **F5**.

Pour voir passer les événements ActiveMQ, dans un autre terminal :

```bash
dotnet run --project Polyveroo/Polyveroo.TrackingClient -- --drivers
```

(`-- --job <jobId>` attend l'acceptation d'une mission puis suit la livraison ; `-- <followId>` suit une livraison déjà acceptée.)

### Clés API (facultatif)

Les clés sont des secrets locaux (`dotnet user-secrets`), jamais dans le dépôt :

```bash
dotnet user-secrets set "OpenRouteService:Enabled" "true" --project Polyveroo/Polyveroo.RoutingService
```

```bash
dotnet user-secrets set "OpenRouteService:ApiKey" "VOTRE_CLE_ORS" --project Polyveroo/Polyveroo.RoutingService
```

```bash
dotnet user-secrets set "JCDecaux:ApiKey" "VOTRE_CLE_JCDECAUX" --project Polyveroo/Polyveroo.JCDecauxProxyService
```

Redémarrer les services ensuite. Sans clé JCDecaux le proxy démarre mais n'a pas de stations : les trajets restent à pied.

---

## Tests

Aucun service, broker ni base n'est à lancer : les tests .NET utilisent des faux services et **SQLite en mémoire** avec le même modèle EF Core,
le test du front simule le WebSocket.

```bash
dotnet test Polyveroo/Polyveroo.TrackingService.Tests
```

```bash
dotnet test gateway/Gateway.slnx
```

```bash
node --test front-end/tests/*.mjs
```

| Projet | Tests | Ce qui est couvert |
|---|---|---|
| `Polyveroo.TrackingService.Tests` (PS7) | 34 | **JobDetailsTests** : trajet le plus rapide et tournée, regroupement d'une mission proche mais pas d'une lointaine, refus d'un regroupement qui ferait rater une heure promise, livreur hors ligne ou inconnu, double acceptation, heure promise reprise du devis. **TrackingTests** : statut sans broker, position publiée sur chaque livraison en cours du livreur, récupération et fin idempotentes, positions refusées après la fin, panne du broker. **TrackingLockTests** : un livreur lent ne bloque pas les autres, la fin attend la dernière position. **PersistenceTests** : livreurs et devis gardés en base après redémarrage, devis acceptable une seule fois, devis expirés refusés puis supprimés. **JobIntegrationTests** : outbox (événement gardé en base si le broker tombe, publié au redémarrage), deux livreurs qui acceptent la même mission en même temps. **RoutingAndQuoteTests** : distance du devis gardée jusqu'à la mission, devis refusé sans livreur, tournée avec un colis déjà récupéré. |
| `Gateway.Tests` (passerelle) | 65 | **AccesTests** : 401 JSON sans session, contrôle du propriétaire d'une commande (403 sinon), rôles admin et restaurateur, identité imposée à la création d'une commande, anti-CSRF par l'en-tête `Origin`, connexion Keycloak avec PKCE, `returnUrl` limité au site. **Ps7Tests** : clé de service obligatoire pour le COO, traduction REST -> SOAP (devis, acceptation, lecture, annulation), erreurs PS7 en JSON, PS7 arrêté ou lent -> 502/504, tracé réservé au client de la commande. **LivreurTests** : livraison complète et échec par l'espace livreur, rôles, livreur automatique. **RelaisTests** : relais YARP vers le COO et le front, liste blanche des routes et des méthodes, COO arrêté -> 502 JSON, configuration invalide refusée au démarrage. **TraceTests** : trace d'un appel de la page jusqu'au COO. |
| `front-end/tests` (front, Node 18+) | 3 | **suivi-stomp.test.mjs** : le client STOMP de la page de suivi s'abonne au topic de la livraison et reçoit ses messages, se reconnecte après une coupure et s'arrête à la fermeture, se connecte au broker sans les cookies du site. |

Le reste du front n'a pas de tests automatiques : il a été vérifié à la main en suivant la [démo](#démo-pas-à-pas) (voir [Limites](#limites-connues-et-prochaines-étapes)).
Le COO a ses propres tests (JUnit et Cucumber, `mvn clean package` dans son dépôt).

Des collections de requêtes sont dans [`docs/test-endpoint`](docs/test-endpoint) :
`Polyveroo-Scenario.postman_collection.json` déroule les 6 scénarios du sujet sur PS7 seul (Postman > Import > **Run collection**),
les identifiants (livreur, devis, mission, suivi) passent automatiquement d'une requête à l'autre.

---

## Documentation des API

- **PS7 (SOAP)** : pas d'OpenAPI, ce n'est pas du REST. Chaque service publie son **WSDL** (`http://localhost:5001/QuoteService.svc?wsdl`, etc.),
  généré par CoreWCF à partir des interfaces `[ServiceContract]` de [`Polyveroo.SharedLibrary/Contracts`](Polyveroo/Polyveroo.SharedLibrary/Contracts).
  Ces interfaces sont commentées opération par opération.
- **COO (REST)** : document **OpenAPI 3** généré à partir de la déclaration des routes (`ApiRegistry` du COO), sur
  http://localhost:8082/openapi.json quand tout est lancé par `launch.py` (8081 si le COO est lancé seul). Il n'est pas exposé par la passerelle.
- **Passerelle (REST)** : pas d'OpenAPI. Ses routes sont peu nombreuses et listées ci-dessous et dans [`GatewayRoutes.cs`](gateway/Gateway/GatewayRoutes.cs) (table `RoutesCoo`).

| Préfixe | Qui l'appelle | Accès | Vers |
|---|---|---|---|
| `/auth/login`, `/auth/register`, `/auth/logout`, `/api/me` | navigateur | public / connecté | Keycloak (OIDC), COO (compte) |
| `/api/coo/**` (liste blanche de routes et de méthodes) | navigateur | selon la route : public, connecté, restaurateur, admin, + contrôle du propriétaire | COO en REST (YARP), `/api/coo/x` -> `/api/x` |
| `/api/ps7/jobs/{jobId}/route` | page de suivi | connecté, client de la commande | PS7 en SOAP |
| `/api/ps7/driver/**` | espace livreur | rôle livreur | PS7 en SOAP |
| `/api/ps7/admin/overview` | espace campus | rôle admin | PS7 en SOAP |
| `/api/service/ps7/*` (devis, acceptation, mission, suivi, annulation) | **le COO** | clé de service `X-Service-Key` | PS7 en SOAP |
| `/{**reste}` | navigateur | public | front statique |

Toute autre route `/api/...` renvoie un 404 JSON.

---

## Démo pas à pas

Lancer `./gateway/launch.py reset` puis `POLYMIAM_DEMO_ECHECS=true ./gateway/launch.py start` (pour l'alerte de l'étape 9), puis ouvrir http://localhost:8080. Pour suivre client et livreur en même temps, utiliser deux navigateurs (ou une fenêtre privée).

1. **Client** : se connecter avec `alice`. Sur l'accueil, filtrer les restaurants (cuisine, petits prix) ou chercher dans l'en-tête, ouvrir un restaurant et ajouter des plats.
2. **Panier** : modifier les quantités ; les **suggestions** (exigence AI3* du COO) se mettent à jour avec le contenu du panier.
3. **Devis** : choisir le lieu de livraison sur la carte et un créneau proposé (créneaux de cuisine, R5* du COO). Le COO demande alors un **devis à PS7** (prix, délai, distance).
   Sans livreur en ligne autour du restaurant, PS7 refuse le devis et la page l'explique.
4. **Livreur** (autre navigateur) : se connecter avec `leo`, ouvrir l'espace livreur, **passer en ligne** (il apparaît au point de rendez-vous). Refaire le devis côté client si besoin.
5. **Client** : **Valider la commande** (réservation du créneau, promotion R6*), puis **Confirmer et payer**. Le COO accepte le devis : PS7 crée la mission et publie `NewDeliveryJob`. Redirection vers le **suivi**.
6. **Livreur** : la mission apparaît. L'ouvrir : trajet le plus rapide (à pied ou Vélo'v), tournée avec ses autres missions, missions **regroupables**, heures promises tenues ou non. **Accepter**.
7. Le livreur se déplace sur la carte vers le restaurant, puis **Récupéré**, puis jusqu'au client et **Livré** (ou **Échec** avec un motif).
   Côté client, la page de suivi reçoit les événements PS7 **en direct** (STOMP sur WebSocket, abonnée au topic de la livraison) : le repère du livreur bouge à chaque position
   et chaque étape (récupéré, livré, échec) s'affiche aussitôt. La position du livreur et le tracé restaurant -> client s'affichent après la récupération.
8. **Commandes** : historique et commandes à venir. Une commande peut être **annulée** dans les 5 s après le paiement, PS7 refuse ensuite si le repas est récupéré.
9. **Campus** : se connecter avec `admin-campus`, ouvrir l'espace campus : livreurs et missions en cours sur la carte (lus dans PS7), statistiques de livraison, **alertes** (A3*) et seuils réglables.
   Avec `POLYMIAM_DEMO_ECHECS=true`, un **Échec** de plus à l'étape 7 ouvre une alerte.

Variante sans espace livreur : `Gateway__LivreurAuto=true ./gateway/launch.py start`, le livreur automatique accepte en 2 s et livre en 10 s environ.
Pour voir le chemin de chaque requête pendant la démo : `./gateway/launch.py trace`.

---

## Fonctionnalités

### Obligatoires (sujet PS7) : toutes faites

| Scénario | Où | Ce que fait Polyveroo |
|---|---|---|
| 1. Devis | `QuoteService.RequestQuote` | prix et délai à partir de la distance ORS, du nombre d'articles et du poids, de l'urgence et des livreurs disponibles ; devis valable 15 min |
| 2. Acceptation du devis | `QuoteService.AcceptQuote` | crée la mission (id, distance, prix, heure promise), publie `NewDeliveryJob` sur un topic ActiveMQ |
| 3. Consultation par un livreur | `JobService.GetPendingJobs`, `GetJobDetails` | trajet le plus rapide à pied ou en vélo JCDecaux, tournée avec les missions en cours du livreur, missions en attente regroupables, respect des heures promises |
| 4. Acceptation par un livreur | `JobService.AcceptJob` | génère le `followId`, crée le topic de la livraison, publie `JobAccepted`, livreur `DELIVERING` |
| 5. Position du livreur | `TrackingService.UpdatePosition` | met à jour le livreur et publie `PositionUpdated` sur le topic de chacune de ses livraisons |
| 6. Fin et nettoyage | `TrackingService.CompleteDelivery` | publie `DeliveryCompleted`, mission `DELIVERED`, livreur libéré, topic supprimé par le broker après 24 h sans abonné |

Contraintes techniques : services CoreWCF séparés (6), OpenRouteService pour les trajets à pied et à vélo et l'optimisation de tournée,
communication événementielle (ActiveMQ, topics), cache. Les choix demandés (découpage, prix, trajet le plus rapide, cache) sont justifiés
dans [Architecture backend](#architecture-backend) et dans [docs/architecture.md](docs/architecture.md).

### En plus du sujet (à regarder pour le bonus)

**Dans PS7**
- **Persistance PostgreSQL**, une base par service (devis, missions, livreurs), au lieu de données en mémoire.
- **Outbox** dans JobService : l'événement est écrit en base dans la même transaction que la mission, puis publié et réessayé toutes les 5 s si le broker est arrêté. Aucune mission n'est perdue.
- **Acceptation du devis rejouable** (idempotente) : un client qui n'a pas reçu la réponse peut réessayer sans créer une 2e mission.
- **Concurrence** : deux livreurs qui acceptent la même mission en même temps, un seul l'obtient (jeton de concurrence EF Core), plus un verrou par livreur.
- **Livraison programmée** : le client donne une heure (`DeliverAt`), PS7 refuse une heure intenable et ne propose la mission aux livreurs qu'1 h 30 avant.
- **Heures promises repoussées** quand un livreur accepte une mission qui allonge sa tournée ; le client les relit.
- **Récupération du colis** (`ConfirmPickup`, événement `DeliveryPickedUp`), **échec de livraison** avec motif (`ReportFailure`, `DeliveryFailed`), **annulation** avant récupération (`CancelJob`).
- **Repli** quand ORS ou JCDecaux ne répondent pas (vol d'oiseau, trajet à pied), pour que les devis continuent.
- **Statut sans broker** (`GetDeliveryStatus`) et abonnement de suivi **durable** pour `TrackingClient` (déconnecté, il retrouve les positions publiées pendant son absence).
- **Connexion ActiveMQ gardée ouverte** dans TrackingService : un trajet publie plusieurs positions par seconde, une connexion par message ralentissait l'affichage ; elle est recréée au prochain envoi si elle casse.
- Client console `TrackingClient` et collection Postman des 6 scénarios.

**Autour de PS7**
- **Front web PolyMiam** complet : catalogue, panier, devis, paiement, historique, profil, et **suivi en direct** sur carte branché sur les topics ActiveMQ de PS7 (STOMP sur WebSocket, client écrit à la main).
- **Espace livreur** : en ligne / hors ligne, missions en attente, détail avec carte (trajet, stations Vélo'v, tournée, regroupement), acceptation, déplacement simulé, récupéré, livré, échec.
- **Espace campus** (admin) : livreurs et missions sur la carte, statistiques et alertes de livraison du COO, réglage des seuils.
- **Passerelle** : point d'entrée unique, connexion **Keycloak** (BFF à cookie, inscription), contrôle des rôles et du **propriétaire** de chaque commande, traduction REST -> SOAP, erreurs JSON lisibles, trace des appels de bout en bout.
- **Livreur automatique** (`Gateway__LivreurAuto`) pour une démo sans second navigateur.
- **Script de lancement** unique (`launch.py`) avec remise à zéro pour la démo.
- **CI GitHub Actions** (compilation) sur chaque push et pull request vers `main`.

---

## Architecture backend

```mermaid
flowchart LR
    Nav([Navigateur]) -->|HTTP + cookie| GW[Passerelle :8080]
    GW -->|OIDC| KC[Keycloak :8180]
    GW -->|HTTP| Front[FrontService :8083]
    GW -->|REST JSON, en-têtes X-User-*| COO[COO STEATS :8082]
    COO -->|REST + X-Service-Key<br>/api/service/ps7| GW
    GW -->|SOAP| Quote
    GW -->|SOAP| Job
    GW -->|SOAP| Driver
    GW -->|SOAP| Tracking
    GW -->|SOAP| Routing
    COO --> CDB[(PostgreSQL COO :5432)]
    subgraph PS7 [Polyveroo : 6 services SOAP CoreWCF]
        Quote[QuoteService :5001] --> Routing[RoutingService :5081]
        Quote --> Driver[DriverService :5003]
        Quote --> Job[JobService :5002]
        Job --> Routing
        Job --> Driver
        Tracking[TrackingService :5004] --> Job
        Tracking --> Driver
        Routing --> Proxy[JCDecauxProxyService :5034]
    end
    Routing --> ORS[(OpenRouteService)]
    Proxy --> JCD[(API JCDecaux)]
    Job -->|événements OpenWire| MQ[(ActiveMQ<br>:61616 OpenWire<br>:61614 WebSocket)]
    Tracking -->|événements OpenWire| MQ
    MQ -.->|STOMP / WebSocket<br>topic de la livraison| Nav
    Quote --> PDB[(PostgreSQL Polyveroo<br>:5433 avec launch.py)]
    Job --> PDB
    Driver --> PDB
```

Principe général : **PS7 est autonome**. Il ne connaît ni les classes ni la base du COO et ne l'appelle jamais ; il pourrait servir un autre client
qu'une plateforme de repas. C'est le COO qui demande les devis, accepte, relit l'état des livraisons et annule, en passant par la passerelle.
Il n'y a pas de dépendance circulaire : Quote -> Job -> Driver / Routing -> proxy JCDecaux, et Tracking -> Job / Driver.

Tous les services PS7 sont des serveurs **SOAP CoreWCF** auto-hébergés (ASP.NET Core, `BasicHttpBinding`), comme l'impose le sujet. Les contrats
`[ServiceContract]`, les objets échangés, les événements et le cache sont dans **`Polyveroo.SharedLibrary`**, référencée par tous : clients et serveurs
compilent contre les mêmes interfaces, un changement de contrat casse la compilation au lieu de casser à l'exécution.

### QuoteService (:5001)

- **Besoin** : « combien ça coûte et quand ça arrive ? » (scénarios 1 et 2). Calcule le prix et le délai, refuse le devis s'il n'y a aucun livreur
  en ligne à moins de 10 km du restaurant ou si l'heure demandée est intenable, puis transforme un devis accepté en mission.
- **Pourquoi à part** : la politique tarifaire change souvent et ne concerne que lui ; c'est aussi le seul point d'entrée d'un client qui n'est pas livreur.
  Prix = (3 € + 1,20 €/km + 0,75 €/article + 1 €/kg) × urgence (×0,90 / ×1 / ×1,30). Le nombre d'articles est toujours connu, le poids est facultatif :
  justification complète dans [docs/architecture.md](docs/architecture.md#politique-tarifaire). Les valeurs sont dans `appsettings.json`.
- **Communication** : appelé en SOAP par la passerelle (pour le COO). Appelle en SOAP RoutingService (`ComputeFastestRoute`), DriverService (`GetAvailableDrivers`) et JobService (`CreateJob`).
- **Données** : base `polyveroo_quotes`, table `quotes` (demande, prix, délai, distance, expiration, mission créée). Les devis expirés jamais acceptés sont supprimés à chaque nouveau devis ;
  un devis accepté est gardé (historique, facturation) et garde l'id de sa mission, ce qui rend l'acceptation rejouable.

### JobService (:5002)

- **Besoin** : « qui livre quoi ? » (scénarios 2 à 4). Crée les missions, les propose aux livreurs avec le détail (trajet, tournée, regroupement), gère l'acceptation, la récupération, la fin, l'échec et l'annulation.
- **Pourquoi à part** : c'est le **seul** service qui modifie une mission ; Quote et Tracking passent par lui. Toutes les règles d'état (une mission acceptée une fois, plus de position après la fin…) sont donc à un seul endroit.
- **Communication** : appelé en SOAP par QuoteService, TrackingService et la passerelle (espace livreur, COO, espace campus). Appelle DriverService et RoutingService (`ComputeFastestRoute`, `ComputeGroupedRoute`).
  Publie sur ActiveMQ : `polyveroo.delivery.jobs.new` (`NewDeliveryJob`), `polyveroo.delivery.jobs.accepted` et `polyveroo.delivery.tracking.<followId>` (`JobAccepted`).
  Des **topics** et pas des queues : une nouvelle mission doit atteindre tous les livreurs, une queue ne la donnerait qu'à un seul.
- **Données** : base `polyveroo_jobs`, tables `jobs` (missions, statut, livreur, `followId`, heure promise, motif d'échec) et `pending_events` (outbox).
  Les missions terminées sont gardées comme historique.

### DriverService (:5003)

- **Besoin** : « où sont les livreurs et sont-ils libres ? ». CRUD des livreurs, statut (`AVAILABLE`, `DELIVERING`, `OFFLINE`), dernière position, livreurs disponibles autour d'un point.
- **Pourquoi à part** : utilisé par Quote, Job et Tracking ; le garder à part évite de dupliquer les règles de disponibilité. Il n'appelle personne, c'est une feuille du graphe.
- **Communication** : SOAP uniquement, appelé par QuoteService, JobService, TrackingService et la passerelle (espace livreur, livreur automatique).
- **Données** : base `polyveroo_drivers`, table `drivers`. Jamais mis en cache : une disponibilité périmée ferait accepter un devis que personne ne peut livrer.

### TrackingService (:5004)

- **Besoin** : « où en est ma livraison ? » (scénarios 5 et 6). Reçoit les positions du livreur, la récupération, la fin ou l'échec, et les publie ; donne le statut courant.
- **Pourquoi à part** : c'est le service le plus sollicité pendant une livraison (une position toutes les quelques secondes) ; il pourrait être multiplié sans toucher aux missions.
- **Communication** : appelé en SOAP par la passerelle (espace livreur ; COO pour `GetDeliveryStatus` à l'ouverture du suivi, aux changements d'étape et après une reconnexion).
  Appelle JobService et DriverService. Publie sur le topic `polyveroo.delivery.tracking.<followId>` : `PositionUpdated`, `DeliveryPickedUp`, `DeliveryCompleted`, `DeliveryFailed`
  (JSON, messages persistants, type dans `NMSType`), écoutés par `TrackingClient` et par la page de suivi du front.
  Un verrou par livreur garde l'ordre des événements d'un même livreur sans bloquer les autres. La connexion au broker est ouverte une fois et réutilisée.
- **Données** : **aucune base**. Il n'a pas d'état propre : il relit JobService et DriverService, donc pas de copie qui pourrait diverger.

### RoutingService (:5081)

- **Besoin** : « par où passer ? ». Trajet le plus rapide entre deux points (marche seule, ou marche -> Vélo'v -> marche), tournée optimisée de plusieurs livraisons (pickup avant dropoff).
- **Pourquoi à part** : utilisé par Quote et Job ; il isole OpenRouteService (clé, quota, pannes) et son cache. On utilise ORS (profils `foot-walking`, `cycling-regular`, optimisation VROOM)
  au lieu d'écrire un calcul d'itinéraire ; le backend garde les décisions métier (à pied ou à vélo, regroupement, heures promises).
- **Repli** : si ORS répond 429/403/5xx ou ne répond pas, estimation à vol d'oiseau × 1,3 (Haversine) à 5 km/h ou 15 km/h, pour ne jamais bloquer un devis.
  Si le proxy JCDecaux est lent ou en erreur (4 s max), le Vélo'v est coupé pendant 1 min et le trajet se fait à pied.
- **Communication** : appelé en SOAP par QuoteService, JobService et la passerelle. Appelle ORS en HTTPS et le proxy JCDecaux en SOAP.
- **Données** : pas de base, seulement le cache `Cache<T>` : itinéraires gardés **24 h** (à pied et à vélo il n'y a pas de trafic, et l'offre gratuite ORS limite les appels).
  Les tournées ne sont pas en cache : elles partent de la position actuelle du livreur, la même requête ne revient presque jamais.

### JCDecauxProxyService (:5034)

- **Besoin** : « où sont les vélos et les places libres ? ». Liste des stations, station la plus proche avec un vélo (départ) ou une place (arrivée).
- **Pourquoi à part** : il isole la clé API JCDecaux et la lenteur de son API. Il n'appelle jamais RoutingService, pour ne pas créer de cycle.
- **Communication** : appelé en SOAP par RoutingService. Appelle l'API REST JCDecaux.
- **Données** : en mémoire. Les stations du contrat configuré (`lyon`) sont **rechargées en tâche de fond toutes les 60 s** : l'API met parfois longtemps à répondre,
  un calcul de trajet prend donc toujours la dernière liste reçue sans attendre. En cas d'erreur l'ancienne liste est gardée. Les contrats (villes) sont en cache 24 h.

### ActiveMQ et PostgreSQL (Docker)

- **ActiveMQ Classic 6** (`Polyveroo/docker/activemq`) : broker des événements de PS7. Les services publient en OpenWire (61616). L'image ajoute :
  - un connecteur **WebSocket (61614)** : le navigateur parle STOMP directement au broker, ce qui évite d'ajouter un relais (SSE ou WebSocket) dans la passerelle pour des messages déjà publiés ;
  - une règle qui supprime les topics de suivi sans abonné depuis 24 h (nettoyage du scénario 6).
- **PostgreSQL 17** (`Polyveroo/compose.yaml`) : **une base par service** dans le même serveur. Chaque service est le seul à lire et écrire ses tables, les autres passent par ses opérations SOAP :
  on peut changer le modèle d'un service sans casser les autres. EF Core (Npgsql), tables créées au démarrage (`EnsureCreated`). Port 5433 avec `launch.py` (le COO prend 5432).

### Passerelle `gateway/` (:8080)

- **Besoin** : point d'entrée du navigateur pour toutes les requêtes HTTP (la seule exception est le WebSocket de suivi, ouvert directement sur ActiveMQ). Authentifie (Keycloak), autorise (rôles et propriétaire de la commande), relaie vers le COO et PS7, sert le front.
- **Pourquoi un service à part** :
  - **BFF à cookie** : la passerelle fait le flux OIDC avec Keycloak et garde les jetons côté serveur ; le navigateur n'a qu'un cookie `HttpOnly`, aucun jeton lisible par du JavaScript.
  - **Liste blanche** : chaque route du COO est déclarée avec ses méthodes, son rôle et son contrôle ; tout le reste est refusé. Le COO reste centré sur le métier.
  - **Un seul traducteur REST <-> SOAP** (`Ps7Client`) : le COO (Java) et le front n'ont pas besoin de client SOAP.
- **Communication** :
  - navigateur -> passerelle : HTTP, cookie de session, anti-CSRF par l'en-tête `Origin` ;
  - passerelle -> COO : relais REST avec **YARP** ; la passerelle efface les en-têtes `X-User-*` reçus puis ajoute `X-User-Id`, `X-User-Name`, `X-User-Roles` du compte connecté.
    Avant de relayer une route de commande, `ControleAcces` vérifie auprès du COO que la commande appartient à l'utilisateur ;
  - COO -> passerelle -> PS7 : `/api/service/ps7/*`, accès de service à service avec la clé `X-Service-Key` (générée par `launch.py`, comparée en temps constant) ;
  - passerelle -> PS7 : SOAP vers Quote, Job, Driver, Tracking et Routing ;
  - passerelle -> Keycloak : OIDC avec PKCE.
- **Données** : aucune base. Session dans le cookie, comptes dans Keycloak, correspondance compte Keycloak -> livreur PS7 en mémoire (recréée au besoin).
- **Livreur automatique** (`LivreurAuto`) : service de fond qui accepte chaque nouvelle mission et la livre en suivant le tracé, pour la démo.

### FrontService `front-end/PolyMiam.FrontService` (:8083)

- **Besoin** : servir les fichiers du front (HTML, CSS, JS, images).
- **Pourquoi à part** : le front change sans redémarrer ni recompiler la passerelle, et la passerelle n'a pas à connaître les fichiers. Seule la passerelle l'appelle, donc le site et l'API ont la même origine et le cookie de session marche sans CORS.
- **Fonctionnement** : petit serveur de fichiers (`FileServer.cs`) : GET/HEAD seulement, types de fichiers autorisés, protection contre `../`, page `404.html`. Aucune donnée.

### Keycloak (:8180)

Comptes et rôles (`livreur`, `restaurateur`, `admin`), connexion et inscription. Realm importé depuis `gateway/keycloak/polymiam-realm.json`, comptes de test créés par `init-comptes.sh`.
On n'a pas réécrit de gestion de mots de passe : c'est un point sensible qu'un outil dédié fait mieux.

### COO / STEATS (:8082, autre dépôt)

Backend Java de PolyMiam : catalogue, commandes, créneaux de cuisine (R5*), promotions (R6*), suggestions (AI3*), suivi et alertes de livraison (A3*), persistance dans sa propre base PostgreSQL.
Côté livraison, il ne voit PS7 que derrière son interface `DeliveryGateway` (implémentée par `Ps7DeliveryProxy`) : au paiement il enregistre la livraison puis accepte le devis
(rejouable, donc un réessai ne crée pas de 2e mission), puis **relit l'état PS7 toutes les 5 s**. PS7 ne le rappelle jamais : pas d'URL de rappel à connaître, un appel raté est rattrapé au passage suivant.

---

## Architecture frontend

Le front est en **HTML, CSS et JavaScript (modules ES) sans framework ni étape de build** : les fichiers de `front-end/public` sont servis tels quels.
Ce choix garde le front simple à lancer (Node ne sert qu'aux tests) et à lire ; chaque page est une vraie page HTML, que la passerelle protège ou non selon son adresse.
Seule dépendance externe : **Leaflet** (cartes OpenStreetMap), chargé depuis un CDN. Le client STOMP du suivi est écrit à la main (70 lignes) : on n'utilise que
CONNECT, SUBSCRIBE et MESSAGE, une bibliothèque aurait été la seule dépendance JavaScript à installer.

### Organisation des fichiers

```text
front-end/
├── PolyMiam.FrontService/   serveur de fichiers (C#)
├── tests/                   tests Node (node --test), hors de public/ pour ne pas être servis
└── public/
    ├── index.html           accueil (ses JS/CSS sont dans pages/accueil/)
    ├── 404.html
    ├── pages/<page>/        une page = un dossier : index.html + <page>.js + <page>.css
    ├── components/<nom>/    éléments réutilisés par plusieurs pages : <nom>.js + <nom>.css
    ├── styles/              styles communs : variables, base, mise en page, blocs
    └── utils/               code commun sans affichage
        └── api/             un module par API appelée
```

Pourquoi ce découpage :

- **un dossier par page** : l'adresse de la page est son dossier (`/pages/suivi/` -> `pages/suivi/index.html`), et tout ce qui ne sert qu'à cette page est à côté ;
  on modifie une page sans toucher aux autres ;
- **`components/`** pour ce qui est affiché sur plusieurs pages, **`styles/`** pour l'apparence commune (une couleur se change à un seul endroit, `variables.css`),
  **`utils/`** pour la logique sans affichage ;
- **`utils/api/`** sépare les appels par service appelé : les pages ne construisent jamais d'URL elles-mêmes, et la règle « devis, mission et suivi passent par le COO »
  se voit dans le code (`ps7.js` ne contient plus que le tracé du suivi).

### Composants (`public/components/`)

| Composant | Rôle | Pourquoi |
|---|---|---|
| `en-tete/` | Web Component `<pm-en-tete>` : logo, navigation, recherche, lieu choisi, nombre d'articles du panier, compte connecté et liens selon le rôle (livreur, campus) | présent sur toutes les pages ; un élément personnalisé s'utilise en une balise et se met à jour seul (événements panier et lieu) |
| `modale/` | `ouvrirModale(dialogue)` : ouvre un `<dialog>` et renvoie une promesse avec le bouton choisi | confirmations (paiement, annulation, échec de livraison) écrites comme un simple `await` |
| `plan/` | petite surcouche de Leaflet : marqueurs, tracés, cadrage, positions valides | les cartes du suivi, du devis, de l'espace livreur et de l'espace campus partagent le même code |

Styles réutilisables (`public/styles/blocs/`) : `bouton`, `carte`, `champ`, `badge`, `puce`, `liste-deroulante`, `entete-page`, tous importés par `styles/main.css`.

Code commun (`public/utils/`) :

| Fichier | Rôle |
|---|---|
| `api/client.js` | `appelerApi` : `fetch` avec le cookie, JSON, erreurs en `ErreurApi`, redirection vers la connexion sur 401 |
| `api/coo.js`, `api/compte.js`, `api/livreur.js`, `api/campus.js`, `api/ps7.js` | appels COO (catalogue, commande, devis, paiement, suivi), compte, espace livreur, espace campus, tracé du suivi |
| `suivi-stomp.js` | `ecouterSuivi(followId, …)` : WebSocket vers ActiveMQ (61614), abonnement STOMP au topic `polyveroo.delivery.tracking.<followId>`, reconnexion toutes les 2 s. Se connecte à `127.0.0.1` quand le site est sur `localhost` (et inversement) : sinon le navigateur envoie les cookies du site, trop gros pour le broker (431) |
| `stockage.js`, `brouillon.js` | panier et lieu dans le `localStorage` ; commande brouillon du COO tenue au même contenu que le panier (pour les suggestions, le devis et la validation) |
| `format.js`, `libelles.js`, `lieux.js`, `site.js` | formats français (prix, heures), libellés des enums de l'API, lieux de livraison du campus, adresses des pages |

### Pages (`public/pages/`)

| Page | Adresse | Pour | Contenu |
|---|---|---|---|
| Accueil | `/` (`index.html` + `pages/accueil/`) | tous | restaurants du campus, filtres par cuisine et prix, recherche |
| Restaurant | `/pages/restaurant/?id=…` | tous | carte du restaurant par catégorie, ajout au panier |
| Panier | `/pages/panier/` | client | quantités, suggestions AI3* |
| Devis | `/pages/devis/` | client | lieu sur la carte, créneau, devis PS7, validation puis paiement avec confirmation (`livraison.js` : carte et créneaux) |
| Suivi | `/pages/suivi/?id=…` | client | étapes de la livraison, livreur et tracé sur la carte, annulation. L'état est lu au COO à l'ouverture ; ensuite les positions arrivent par ActiveMQ et déplacent le repère, et chaque événement d'étape fait relire le COO. Avant l'acceptation (pas encore de `followId`) la page relit le COO toutes les 5 s, et toutes les 10 s si le broker est coupé |
| Commandes | `/pages/commandes/` | client | commandes à venir et historique |
| Profil | `/pages/profil/` | connecté | compte, lien vers la console de compte Keycloak, déconnexion |
| Connexion | `/pages/connexion/` | tous | connexion et inscription (redirigent vers Keycloak par la passerelle) |
| Espace livreur | `/pages/livreur/` | rôle livreur | statut, missions, détail avec carte, acceptation, déplacement simulé, récupéré / livré / échec |
| Espace campus | `/pages/campus/` | rôle admin | livreurs et missions sur la carte, statistiques, alertes et seuils |
| Guide | `/pages/guide/` | équipe | catalogue des composants et des couleurs du site (référence de style) |

---

## Limites connues et prochaines étapes

Ce qui ne marche pas ou pas complètement :

- **Pas d'interface restaurateur ni de création de restaurant** dans le front : les routes existent (passerelle et COO : plats, horaires et capacités, restaurants)
  mais s'utilisent seulement par l'API ; le compte `resto` n'a donc pas de page à lui.
- **Le front n'a qu'un test automatique** (le client STOMP). La CI compile `Polyveroo/Polyveroo.slnx` mais ne lance aucun test : le projet `Polyveroo.TrackingService.Tests`
  n'est pas dans la solution, et les tests de la passerelle et du front ne sont pas dans la CI. Les trois suites passent en local (34, 65 et 3 tests).
- **Le WebSocket ActiveMQ n'est pas authentifié** : en local, qui connaît un `followId` peut écouter les positions de cette livraison. Il faudrait des identifiants
  STOMP par client ou un relais par la passerelle, qui vérifierait que la commande appartient à l'utilisateur.
- Le suivi du front n'est **pas durable** : pendant une coupure il ne reçoit pas les positions, il relit seulement la dernière au COO en se reconnectant.
- **Annulation** possible seulement dans les 5 s après le paiement côté PolyMiam ; pas de réattribution d'une mission en échec à un autre livreur.
- Le verrou de `AcceptJob` est dans le processus : avec plusieurs instances de JobService, deux acceptations par le même livreur ne seraient pas sérialisées
  (deux livreurs sur la même mission restent protégés par la base).
- L'heure repoussée d'une mission est la fin de toute la tournée (`Route` n'a pas les heures de passage), donc plus tardive que nécessaire pour une mission livrée en premier.
- Pas de migrations de base (`EnsureCreated`) : si le modèle change, `docker compose down -v`.
- Le broker et les appels SOAP ne sont pas dans une même transaction : un événement peut arriver deux fois (les consommateurs dédoublonnent avec `EventId`).
- Les services PS7 n'authentifient pas leurs appelants : ils n'écoutent qu'en local et seule la passerelle est exposée.

Prochaines étapes :

- page restaurateur (carte, horaires, capacités) et page d'administration des restaurants ;
- tests de bout en bout du front (Playwright), et tous les tests (PS7, passerelle, front) dans la CI ;
- WebSocket de suivi authentifié ou relayé par la passerelle ;
- réattribution automatique d'une mission en échec ;
- migrations EF Core et images Docker de tous les services pour un vrai déploiement, avec authentification entre services (mTLS ou jetons client credentials) ;
- heures de passage par arrêt dans une tournée, pour repousser chaque heure promise au plus juste.

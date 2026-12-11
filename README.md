# Projet PS7 - Middleware SI4 FISA

Équipe A, projet **PolyMiam** (service de livraison : **Polyveroo**).

Ce dépôt contient notre service de livraison Polyveroo (le sujet PS7) et tout ce qui permet de le brancher sur PolyMiam, l'appli de commande de repas qu'on a faite en COO : une passerelle avec Keycloak et le front web. Le backend COO (STEATS, en Java) est dans un [autre dépôt](https://github.com/PNS-Conception/coo-si4-26-27-coo-steats-group-2).

Ce README sert de rapport. Pour plus de détails sur nos choix (prix, cache, regroupement, messagerie...) on a tout mis dans [docs/architecture.md](docs/architecture.md). Le sujet est dans [docs/Polyveroo-consignes.md](docs/Polyveroo-consignes.md) et notre façon de travailler avec Git dans [CONTRIBUTING.md](CONTRIBUTING.md).

## L'équipe

| Nom | Rôle |
|---|---|
| Luc BERNACKI | PO |
| Tom ABERT--SIFFERLEN | QA |
| Hugo MELEIRO | Ops |
| Swann WILLIAME-NEURANTER | EIM |
| Raphaël GOURE | SA |

## Lancer le projet

### Ce qu'il faut installer

- .NET 10 et Docker pour PS7
- en plus, pour lancer tout PolyMiam : JDK 21, Maven 3.9+, Python 3 et le dépôt du COO cloné à côté de celui-ci (`../coo-si4-26-27-coo-steats-group-2`)
- Node 18+ pour les tests du front (rien à installer avec npm)

Les clés OpenRouteService et JCDecaux ne sont pas obligatoires. Sans elles les trajets sont estimés à vol d'oiseau et on ne propose pas de Vélo'v, mais tout marche quand même.

### Tout lancer (front + back)

On a fait un script Python qui lance tout d'un coup : les conteneurs Docker (ActiveMQ, les deux PostgreSQL, Keycloak), les 6 services PS7, le COO, le front et la passerelle.

```bash
./gateway/launch.py start
```

```bash
./gateway/launch.py stop
```

Le premier `start` est un peu long (compilation .NET + dépendances Maven du COO). Les logs vont dans `gateway/logs/`. Les autres commandes :

- `reset` : efface toutes les bases (il demande confirmation), à faire avant une démo puis relancer avec `start`
- `status` : ce qui tourne
- `logs [coo] [ps7]` : les logs du COO et/ou de PS7 en direct
- `trace` : affiche le chemin de chaque requête (page du front -> passerelle -> COO / PS7 / Keycloak), pratique pour débugger

Le script passe ses variables d'environnement aux services, donc on peut activer deux options pour la démo :

```bash
Gateway__LivreurAuto=true ./gateway/launch.py start
```

```bash
POLYMIAM_DEMO_ECHECS=true ./gateway/launch.py start
```

La première ajoute un livreur automatique qui accepte et livre chaque commande tout seul. La deuxième fait démarrer le COO avec des livraisons passées juste en dessous du seuil d'alerte, pour pouvoir montrer une alerte A3* en direct.

Une fois lancé :

- le site : http://localhost:8080
- l'espace livreur : http://localhost:8080/pages/livreur/ (comptes `leo` et `ines`)
- l'espace campus : http://localhost:8080/pages/campus/ (compte `admin-campus`)
- Keycloak : http://localhost:8180
- la console ActiveMQ : http://localhost:8161 (compte `admin`, mot de passe `ACTIVEMQ_WEB_PASSWORD`)

Les comptes de test sont `alice`, `bob`, `chloe` (clients), `resto`, `admin-campus`, `leo` et `ines`. Le mot de passe est généré au premier lancement et rangé dans `gateway/.env` (`POLYMIAM_TEST_PASSWORD`), ce fichier n'est pas commité. Le script y range aussi les autres secrets locaux : les mots de passe du broker (`POLYVEROO_BROKER_PS7_PASSWORD`, `POLYVEROO_BROKER_LECTEUR_PASSWORD`, `ACTIVEMQ_WEB_PASSWORD`) et le secret du client Keycloak du COO (`COO_CLIENT_SECRET`). S'il en manque (ancien `.env`), il les ajoute au prochain `start`.

### Lancer seulement PS7

Le broker n'accepte plus de connexion anonyme : il faut lui donner les mots de passe de ses comptes (par exemple ceux de `gateway/.env`) avant de le lancer.

```bash
set -a && . gateway/.env && set +a
```

```bash
cd Polyveroo && docker compose up -d --build && cd ..
```

```bash
Job__BrokerPassword=$POLYVEROO_BROKER_PS7_PASSWORD Tracking__BrokerPassword=$POLYVEROO_BROKER_PS7_PASSWORD dotnet run --project Polyveroo/Polyveroo
```

Le compose lance ActiveMQ (61616, console 8161) et PostgreSQL (5432). Le projet `Polyveroo` est juste un launcher qui démarre les 6 services dans le même terminal. Sous Visual Studio on peut aussi ouvrir `Polyveroo/Polyveroo.slnx` et lancer le profil **Polyveroo - tous les services**.

Chaque service crée sa base au premier démarrage. Le `--build` reconstruit l'image ActiveMQ si on avait un broker d'une ancienne version (sans comptes, avec le port WebSocket 61614 qui n'existe plus).

Pour voir les événements passer sur ActiveMQ, on a un petit client console. Il se connecte avec le compte `lecteur`, qui peut seulement s'abonner (mot de passe `POLYVEROO_BROKER_LECTEUR_PASSWORD`, déjà chargé par la commande `set -a` ci-dessus) :

```bash
dotnet run --project Polyveroo/Polyveroo.TrackingClient -- --drivers
```

(`-- --job <jobId>` attend qu'un livreur accepte la mission puis suit la livraison, `-- <followId>` suit directement une livraison.)

### Clés API

Les clés sont dans les user-secrets de .NET, jamais dans le dépôt :

```bash
dotnet user-secrets set "OpenRouteService:Enabled" "true" --project Polyveroo/Polyveroo.RoutingService
```

```bash
dotnet user-secrets set "OpenRouteService:ApiKey" "VOTRE_CLE_ORS" --project Polyveroo/Polyveroo.RoutingService
```

```bash
dotnet user-secrets set "JCDecaux:ApiKey" "VOTRE_CLE_JCDECAUX" --project Polyveroo/Polyveroo.JCDecauxProxyService
```

## Tests

Pas besoin de lancer Docker ou les services : les tests .NET utilisent des faux services et SQLite en mémoire (même modèle EF Core que PostgreSQL), et le test du front simule l'EventSource du navigateur.

```bash
dotnet test Polyveroo/Polyveroo.TrackingService.Tests
```

```bash
dotnet test gateway/Gateway.slnx
```

```bash
node --test front-end/tests/*.mjs
```

**PS7 (34 tests)** : on teste surtout ce qui pouvait mal tourner dans les scénarios. Le détail d'une mission (trajet le plus rapide, tournée, regroupement d'une mission proche mais pas d'une loin, pas de regroupement si ça met une livraison en retard), les livreurs hors ligne ou inconnus, une mission acceptée deux fois, deux livreurs qui acceptent en même temps. Côté suivi : statut sans broker, position publiée sur toutes les livraisons en cours du livreur, plus de position après la fin, panne du broker. Et la persistance : données gardées après un redémarrage, devis acceptable une seule fois, devis expirés supprimés, et l'outbox (un événement non publié parce que le broker est tombé part au redémarrage).

**Passerelle (101 tests)** : surtout la sécurité et le relais. Pas de session = 401, pas propriétaire de la commande = 403, rôles admin / restaurateur / livreur, anti-CSRF, connexion Keycloak avec PKCE, jeton `client_credentials` du COO (absent, expiré, mauvaise audience, mauvaise signature, autre émetteur = 401, sans le rôle `ps7-client` = 403), renouvellement de la session (nouveaux rôles, session fermée si Keycloak refuse), suivi en direct (seulement sa commande, pas de position avant la récupération, fin du flux et désabonnement, broker en panne = 503), limitation de débit (429 en JSON), validation des positions et des énumérations, corps trop gros = 413, en-têtes de sécurité, traduction REST vers SOAP, erreurs quand PS7 ou le COO sont arrêtés, liste blanche des routes, livreur automatique.

**Front (3 tests)** : le client du suivi en direct (flux SSE de la passerelle pour la bonne commande et jamais le broker, positions et étapes transmises, reconnexion après une coupure).

Le reste du front a été testé à la main en suivant la démo ci-dessous. Le COO a ses propres tests dans son dépôt (`mvn clean package`).

Il y a aussi une collection Postman dans [`docs/test-endpoint`](docs/test-endpoint) qui déroule les 6 scénarios du sujet sur PS7 seul (Import puis Run collection), les ids passent d'une requête à l'autre automatiquement.

## Documentation des API

PS7 est en SOAP donc on n'a pas d'OpenAPI pour lui : chaque service a son WSDL (par exemple http://localhost:5001/QuoteService.svc?wsdl), généré à partir des interfaces de `Polyveroo.SharedLibrary/Contracts`, qu'on a commentées.

Le COO génère son OpenAPI à partir de ses routes, il est sur http://localhost:8082/openapi.json quand tout est lancé avec le script.

La passerelle n'a pas d'OpenAPI non plus, elle a peu de routes :

- `/auth/*` et `/api/me` : connexion Keycloak et compte connecté
- `/api/coo/**` : relayé vers le COO, seulement les routes listées dans `GatewayRoutes.cs` (avec le rôle demandé et le contrôle du propriétaire)
- `/api/ps7/driver/**` : l'espace livreur (rôle livreur)
- `/api/ps7/admin/overview` : l'espace campus (rôle admin)
- `/api/ps7/jobs/{jobId}/route` : le tracé affiché sur la page de suivi (seulement pour le client de la commande)
- `/api/suivi/{orderId}` : le suivi en direct de la page de suivi, en Server-Sent Events (seulement pour le client de la commande, événements `pret`, `position` après la récupération, `etape`)
- `/api/service/ps7/*` : appelé par le COO avec un jeton OAuth2 `client_credentials` de Keycloak (rôle `ps7-client`), pour les devis, l'acceptation, la lecture des missions et l'annulation
- tout le reste va au front, sauf les autres `/api/...` qui renvoient un 404

## Démo

On lance `./gateway/launch.py reset` puis `POLYMIAM_DEMO_ECHECS=true ./gateway/launch.py start` et on ouvre http://localhost:8080. Le plus simple est d'avoir deux navigateurs (ou une fenêtre privée) : un pour le client, un pour le livreur.

1. Côté client, se connecter avec `alice`, choisir un restaurant et ajouter des plats. Le panier affiche des suggestions (AI3* du COO).
2. Côté livreur, se connecter avec `leo`, aller dans l'espace livreur et passer en ligne. Sans livreur en ligne PS7 refuse les devis, la page l'explique.
3. Côté client, sur la page du devis : choisir le lieu de livraison et un créneau (R5* du COO). Le COO demande un devis à PS7 et on voit le prix et l'heure.
4. Valider la commande (réservation du créneau et promo R6*) puis confirmer et payer. Là le COO accepte le devis, PS7 crée la mission et on arrive sur la page de suivi.
5. Côté livreur, la mission apparaît. En l'ouvrant on voit le trajet (à pied ou en Vélo'v), sa tournée et les autres missions qu'il pourrait prendre en même temps. On accepte.
6. Le livreur se déplace sur la carte, on clique sur Récupéré puis Livré (ou Échec avec un motif). Côté client la page de suivi se met à jour en direct : le livreur bouge sur la carte et les étapes s'affichent.
7. La page Commandes montre l'historique. On peut annuler une commande pendant 5 s après le paiement.
8. Se connecter avec `admin-campus` et ouvrir l'espace campus : les livreurs et missions sur une carte, les stats et les alertes. Grâce à `POLYMIAM_DEMO_ECHECS`, un échec de plus à l'étape 6 déclenche une alerte.

Si on n'a pas envie de jouer le livreur, on lance avec `Gateway__LivreurAuto=true` et un livreur automatique accepte en 2 s et livre en 10 s environ.

## Fonctionnalités

### Ce que demande le sujet

Les 6 scénarios sont faits :

1. **Devis** (`QuoteService.RequestQuote`) : prix et délai à partir de la distance ORS, du nombre d'articles, du poids, de l'urgence et des livreurs disponibles.
2. **Acceptation du devis** (`QuoteService.AcceptQuote`) : création de la mission et événement `NewDeliveryJob`.
3. **Consultation par un livreur** (`JobService.GetJobDetails`) : trajet le plus rapide à pied ou en vélo JCDecaux, tournée avec ses missions en cours, missions regroupables, vérification des heures promises.
4. **Acceptation par un livreur** (`JobService.AcceptJob`) : `followId`, topic de la livraison, événement `JobAccepted`.
5. **Position du livreur** (`TrackingService.UpdatePosition`) : événement `PositionUpdated`.
6. **Fin et nettoyage** (`TrackingService.CompleteDelivery`) : `DeliveryCompleted`, livreur libéré, topic supprimé par ActiveMQ au bout de 24 h sans abonné.

On a aussi les contraintes techniques : services CoreWCF séparés, OpenRouteService, ActiveMQ et du cache.

### En plus

Dans PS7 :

- les données sont dans PostgreSQL (une base par service) et pas en mémoire
- une outbox dans JobService : si ActiveMQ est arrêté, les événements restent en base et partent quand il revient
- accepter deux fois le même devis renvoie la même mission, comme ça le COO peut réessayer sans risque
- si deux livreurs acceptent la même mission en même temps, un seul l'a
- livraison programmée : le client donne une heure, PS7 refuse si elle est impossible et ne montre la mission aux livreurs qu'1 h 30 avant
- si un livreur accepte une mission qui rallonge sa tournée, les heures promises sont repoussées
- colis récupéré, échec avec un motif et annulation avant récupération
- si ORS ou JCDecaux ne répondent pas, on continue avec une estimation (vol d'oiseau, à pied)
- TrackingService garde sa connexion ActiveMQ ouverte (avant on en ouvrait une par position et la carte ramait)

Autour de PS7 :

- le front PolyMiam complet, avec un suivi en direct branché sur les topics ActiveMQ
- l'espace livreur et l'espace campus
- la passerelle avec Keycloak, les rôles et le contrôle du propriétaire des commandes
- le livreur automatique, le script de lancement et la trace des requêtes

## Architecture backend

```mermaid
flowchart LR
    Nav([Navigateur]) -->|HTTP| GW[Passerelle :8080]
    GW --> KC[Keycloak :8180]
    GW --> Front[Front :8083]
    GW -->|REST| COO[COO :8082]
    COO -->|REST + jeton client_credentials| GW
    COO -.->|jeton| KC
    GW -->|SOAP| PS7
    subgraph PS7 [Polyveroo]
        Quote[Quote :5001] --> Routing[Routing :5081]
        Quote --> Driver[Driver :5003]
        Quote --> Job[Job :5002]
        Job --> Routing
        Job --> Driver
        Tracking[Tracking :5004] --> Job
        Tracking --> Driver
        Routing --> Proxy[JCDecauxProxy :5034]
    end
    Routing --> ORS[(OpenRouteService)]
    Proxy --> JCD[(API JCDecaux)]
    Job --> MQ[(ActiveMQ)]
    Tracking --> MQ
    MQ -.->|abonnement lecteur| GW
    Quote --> DB[(PostgreSQL)]
    Job --> DB
    Driver --> DB
    COO --> CDB[(PostgreSQL COO)]
```

L'idée de départ c'est que PS7 doit pouvoir servir n'importe quel client, pas seulement PolyMiam. Donc PS7 ne connaît pas le COO et ne l'appelle jamais : c'est le COO qui demande les devis, accepte, relit l'état des livraisons toutes les 5 s et annule, en passant par la passerelle.

Les 6 services PS7 sont des serveurs SOAP CoreWCF. Les interfaces, les objets échangés et les événements sont dans `Polyveroo.SharedLibrary`, que tous les projets utilisent : si on change un contrat ça ne compile plus au lieu de planter à l'exécution. On a fait attention à ne pas avoir d'appels en boucle entre services.

On a découpé en se demandant à quelle question répond chaque service.

### QuoteService (5001) : combien ça coûte ?

Il calcule le prix et le délai d'un devis, et transforme un devis accepté en mission. Le prix c'est `(3 € + 1,20 €/km + 0,75 €/article + 1 €/kg) x urgence` (0,90 / 1 / 1,30). On a pris le nombre d'articles parce qu'on l'a toujours, et le poids en plus (facultatif) parce qu'un repas lourd est plus dur à porter. Le devis est refusé s'il n'y a aucun livreur en ligne à moins de 10 km. On l'a mis à part parce que la tarification change souvent et ne concerne que lui.

Il est appelé par la passerelle (pour le COO) et appelle RoutingService, DriverService et JobService en SOAP. Ses devis sont dans la base `polyveroo_quotes`. Les devis expirés sont supprimés, les devis acceptés gardés avec l'id de leur mission.

### JobService (5002) : qui livre quoi ?

Il gère les missions du début à la fin : création, proposition aux livreurs avec le détail (trajet, tournée, regroupement), acceptation, récupération, fin, échec, annulation. C'est le seul service qui a le droit de modifier une mission, comme ça toutes les règles sont au même endroit.

Il est appelé par QuoteService, TrackingService et la passerelle, et appelle DriverService et RoutingService. Il publie sur ActiveMQ `NewDeliveryJob` et `JobAccepted`. On utilise des topics et pas des queues parce qu'une nouvelle mission doit arriver à tous les livreurs, pas à un seul. Base `polyveroo_jobs` avec les missions et la table de l'outbox.

### DriverService (5003) : où sont les livreurs ?

Les livreurs, leur statut (disponible, en livraison, hors ligne) et leur dernière position. Quote, Job et Tracking en ont besoin, donc on l'a sorti pour ne pas dupliquer les règles de disponibilité. Il n'appelle personne. Base `polyveroo_drivers`. On ne le met pas en cache : une dispo périmée ferait accepter un devis que personne ne peut livrer.

### TrackingService (5004) : où en est ma livraison ?

Il reçoit les positions du livreur, la récupération, la fin ou l'échec, et les publie sur le topic de la livraison (`polyveroo.delivery.tracking.<followId>`). C'est le service le plus appelé pendant une livraison donc c'est bien qu'il soit à part. Il n'a pas de base : il relit JobService et DriverService, comme ça pas de données en double. Il est appelé par la passerelle (espace livreur et COO).

### RoutingService (5081) : par où passer ?

Il calcule le trajet le plus rapide (à pied, ou à pied + Vélo'v + à pied) et les tournées de plusieurs livraisons avec OpenRouteService. On n'allait pas recoder un calcul d'itinéraire, par contre les décisions (vélo ou pas, regroupement, heures promises) restent chez nous. Si ORS ne répond pas on fait une estimation à vol d'oiseau, et si le proxy JCDecaux met plus de 4 s on oublie le vélo pendant 1 min. Les itinéraires sont en cache 24 h (pas de bouchons à pied ou à vélo, et le quota gratuit ORS est limité).

### JCDecauxProxyService (5034) : où sont les vélos ?

Il trouve la station la plus proche avec un vélo ou une place. Il garde la clé JCDecaux pour lui. L'API JCDecaux est parfois très lente, donc il recharge les stations de Lyon en tâche de fond toutes les minutes et répond avec la dernière liste qu'il a.

### ActiveMQ et PostgreSQL

ActiveMQ tourne dans Docker. JobService et TrackingService publient dessus avec le compte `polyveroo`, le seul qui peut écrire. La passerelle et le TrackingClient utilisent le compte `lecteur`, qui ne peut que s'abonner. Il n'y a plus de connexion anonyme, et seul le port OpenWire (61616) est ouvert : on a enlevé le WebSocket, l'AMQP, le STOMP et le MQTT de la configuration de l'image. Le navigateur ne parle plus au broker. Avant, n'importe qui pouvait écouter toutes les livraisons ou publier de fausses positions.

PostgreSQL tourne aussi dans Docker, avec une base par service. Un service ne lit jamais les tables d'un autre, il passe par ses opérations SOAP. Avec le script, la base PS7 est sur le port 5433 parce que celle du COO prend déjà 5432.

### La passerelle (8080)

C'est par là que passent toutes les requêtes du navigateur, y compris le suivi en direct. Elle gère la connexion Keycloak et garde les jetons côté serveur, le navigateur n'a qu'un cookie. Elle ne laisse passer vers le COO que les routes qu'on a listées, vérifie les rôles et vérifie auprès du COO que la commande appartient bien à l'utilisateur. Elle ajoute ensuite des en-têtes `X-User-*` pour que le COO sache qui appelle (en effaçant ceux envoyés par le navigateur).

Elle traduit aussi le REST en SOAP pour PS7. Comme ça ni le COO en Java ni le front n'ont besoin d'un client SOAP. Le COO l'appelle sur `/api/service/ps7/*` avec un jeton OAuth2 `client_credentials` qu'il demande à Keycloak (client `polymiam-coo`). La passerelle vérifie la signature avec la clé publique de Keycloak, l'émetteur, l'audience `polymiam-gateway`, l'expiration et le rôle `ps7-client`. Elle utilise YARP pour relayer vers le COO et le front. Elle n'a pas de base. C'est aussi elle qui fait tourner le livreur automatique.

Pour le suivi en direct, elle ouvre un flux Server-Sent Events par page de suivi (`/api/suivi/{orderId}`). Elle vérifie la session et que la commande appartient bien à l'utilisateur. Elle demande le `followId` au COO (jamais au navigateur), puis s'abonne elle-même au topic de la livraison. Elle ne transmet que ce que le client a le droit de voir : pas la position du livreur avant qu'il ait récupéré le repas, pas d'identifiant de livreur.

Le reste de la sécurité est aussi dans la passerelle :

- **Limitation de débit** : par utilisateur, ou par IP s'il n'est pas connecté, sur `/api` et `/auth`. Les limites sont plus strictes sur la connexion, sur les appels du COO, sur les positions des livreurs et sur le nombre de suivis ouverts en même temps. Au-delà, on renvoie 429 en JSON avec `Retry-After`. Les valeurs sont dans `Gateway:Limites`.
- **Validation des paramètres** avant d'appeler PS7 : positions (latitude et longitude dans les bornes), statuts et motifs connus, demande de devis complète. Les corps de plus de 64 Ko sont refusés (413).
- **Renouvellement de la session** : les jetons Keycloak durent 5 min, et la passerelle les renouvelle avec le refresh token. Si Keycloak refuse (compte désactivé, session révoquée) ou ne répond pas, la session est fermée. Les rôles sont relus à chaque renouvellement.
- **En-têtes de sécurité** sur toutes les réponses : CSP sans script inline, `X-Frame-Options`, `X-Content-Type-Options`, `Referrer-Policy`, et `Cache-Control: no-store` sur l'API. Hors développement, on ajoute aussi la redirection HTTPS et HSTS.

### Le serveur du front (8083)

Un petit serveur C# qui sert les fichiers du front. Seule la passerelle l'appelle, donc le site et l'API ont la même adresse et on n'a pas de problème de CORS avec le cookie.

### Keycloak (8180)

Les comptes, les rôles et l'inscription. On n'a pas voulu gérer les mots de passe nous-mêmes.

## Architecture frontend

Le front est en HTML, CSS et JavaScript sans framework et sans build, les fichiers sont servis tels quels. On voulait quelque chose de simple à lancer et à lire. La seule librairie est Leaflet pour les cartes. Pour le suivi en direct, on utilise l'`EventSource` du navigateur sur le flux de la passerelle, dans `utils/suivi-direct.js` (50 lignes, avec la reconnexion).

```text
front-end/
├── PolyMiam.FrontService/   le serveur de fichiers
├── tests/                   les tests Node
└── public/
    ├── index.html           l'accueil
    ├── pages/               une page par dossier
    ├── components/          ce qui est réutilisé sur plusieurs pages
    ├── styles/              le CSS commun
    └── utils/               le JS commun, dont utils/api/ pour les appels
```

On a mis chaque page dans son propre dossier avec son HTML, son JS et son CSS : l'URL de la page correspond au dossier, et quand on modifie une page on ne touche pas aux autres. Ce qui sert à plusieurs pages va dans `components/`, `styles/` ou `utils/`. Les appels aux API sont tous dans `utils/api/` (un fichier par service), les pages ne construisent jamais d'URL elles-mêmes.

### Composants

- `en-tete` : l'en-tête de toutes les pages (navigation, recherche, panier, compte, liens selon le rôle). C'est un Web Component `<pm-en-tete>`, on le met en une balise.
- `modale` : ouvre une boîte de dialogue et attend la réponse, utilisé pour les confirmations.
- `plan` : une surcouche de Leaflet utilisée par toutes les cartes.

Dans `styles/` il y a les variables (couleurs, espacements) et des blocs réutilisés (boutons, cartes, champs, badges...). Dans `utils/` il y a le panier dans le localStorage, le formatage des prix et des heures, les lieux du campus, et `suivi-direct.js` pour le suivi en direct.

### Pages

| Page | Contenu |
|---|---|
| Accueil (`/`) | les restaurants, filtres et recherche |
| `pages/restaurant/` | la carte d'un restaurant |
| `pages/panier/` | le panier et les suggestions |
| `pages/devis/` | lieu, créneau, devis, validation et paiement |
| `pages/suivi/` | suivi de la livraison sur une carte, annulation |
| `pages/commandes/` | commandes à venir et historique |
| `pages/profil/` | le compte |
| `pages/connexion/` | connexion et inscription |
| `pages/livreur/` | l'espace livreur |
| `pages/campus/` | l'espace campus (admin) |
| `pages/guide/` | notre guide de style avec les composants et les couleurs |

La page de suivi lit l'état de la commande au COO en arrivant, puis écoute le topic ActiveMQ de la livraison. Le livreur bouge sur la carte à chaque position et la page relit le COO à chaque changement d'étape. Tant que la mission n'est pas acceptée elle relit le COO toutes les 5 s, et toutes les 10 s si le broker est coupé.

## Ce qui manque

- Il n'y a pas de page restaurateur ni de page pour créer un restaurant. Les routes existent dans le COO et la passerelle, mais on ne peut les utiliser que par l'API.
- La CI compile PS7 mais ne lance aucun test : le projet de tests n'est pas dans la solution, et les tests de la passerelle et du front ne sont pas dans la CI. En local tout passe.
- Si la page de suivi perd la connexion, elle ne récupère pas les positions manquées, juste la dernière.
- On ne peut annuler que pendant 5 s après le paiement, et une mission en échec n'est pas redonnée à un autre livreur.
- Pas de migrations de base : si le modèle change il faut tout effacer (`docker compose down -v`).
- Un même événement peut arriver deux fois (les clients peuvent les trier avec `EventId`).

Si on avait eu plus de temps on aurait fait la page restaurateur, des tests du front de bout en bout, tous les tests dans la CI et la réattribution des missions en échec.

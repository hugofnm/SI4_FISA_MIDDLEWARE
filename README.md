# Middleware - SI4 FISA

## Team

**Luc BERNACKI - PO** \
S’assure que le projet répond bien aux besoins fonctionnels, centralise les documents d’analyse/conception et veille à ce que les fonctionnalités, notamment IA, restent cohérentes avec les besoins utilisateurs.

**Tom ABERT--SIFFERLEN - QA** \
Garantit la qualité du projet grâce aux tests, au contrôle du code, aux performances et à la validation du comportement des fonctionnalités, y compris celles liées à l’IA.

**Hugo MELEIRO - Ops** \
Gère le dépôt Git, les branches, commits, pull requests et la CI/CD. Il s’assure que le code est correctement intégré, testé et versionné.

**Swann WILLIAME-NEURANTER - EIM** \
Gère les interactions avec les services externes comme la livraison, le paiement ou l’IA. Il définit les données échangées et prévoit les erreurs, indisponibilités ou changements d’API.

**Raphaël GOURE - SA** \
Définit l’architecture globale du système, les composants, les flux de données et les choix techniques pour garantir évolutivité et maintenabilité.

## Développement
Plus d'informations sur [CONTRIBUTING.md](CONTRIBUTING.md)

Les choix de conception (découpage des services, messagerie, prix, trajets et regroupement, cache, nettoyage) sont expliqués dans [docs/architecture.md](docs/architecture.md).

## Démarrer dans Visual Studio

Prérequis : Visual Studio 2026 avec la charge de travail **Développement ASP.NET et web**, et le SDK .NET 10. Une connexion Internet est nécessaire à la première restauration des packages NuGet.

1. Ouvrir `Polyveroo/Polyveroo.slnx` dans Visual Studio.
2. Démarrer Docker Desktop puis exécuter `docker compose up -d` depuis le dossier `Polyveroo` : ça lance ActiveMQ et PostgreSQL (obligatoire, JobService, DriverService et QuoteService enregistrent leurs données en base).
3. Sélectionner le profil de démarrage **Polyveroo - tous les services** dans la barre d'outils, puis appuyer sur **F5**. Visual Studio restaure et compile les projets et démarre les six services SOAP.
4. Pour vérifier un service, ouvrir par exemple http://localhost:5001/QuoteService.svc?wsdl ou http://localhost:5004/TrackingService.svc?wsdl. Les autres services sont accessibles sur les ports 5002 (Job), 5003 (Driver), 5034 (JCDecaux) et 5081 (Routing). Voir [TrackingService](Polyveroo/Polyveroo.TrackingService/README.md) pour le suivi et ses limites.

Les services s'utilisent via SOAP (le front PolyMiam passe par la passerelle, voir [plus bas](#lancer-polymiam-complet-front-passerelle-coo)). Les requêtes de test sont dans [`docs/test-endpoint`](docs/test-endpoint) :
`Polyveroo-Scenario.postman_collection.json` déroule les 6 scénarios du sujet dans l'ordre (Postman > Import, puis **Run collection**),
les identifiants (livreur, devis, mission, suivi) sont récupérés automatiquement d'une requête à l'autre.

## Démarrer sans Visual Studio

Depuis la racine du dépôt, avec le SDK .NET 10 :

```bash
cd Polyveroo && docker compose up -d && cd ..
dotnet run --project Polyveroo/Polyveroo
```

`docker compose up -d` lance ActiveMQ (OpenWire 61616, WebSocket/STOMP 61614, console sur 8161) et PostgreSQL 17 (5432), tous seulement sur la machine locale.
Après une mise à jour du dépôt, utiliser `docker compose up -d --build` dans `Polyveroo` pour activer le connecteur WebSocket du broker existant.
Au premier démarrage, chaque service crée sa base (`polyveroo_jobs`, `polyveroo_drivers`, `polyveroo_quotes`) et ses tables.
`docker compose down` arrête tout en gardant les données ; `docker compose down -v` efface aussi les données (à faire si le modèle des tables a changé).

Le projet `Polyveroo` est un launcher : il compile et démarre les six services dans le même terminal, avec le nom du service devant chaque ligne de log. Ctrl+C arrête tout.

Pour voir les événements ActiveMQ pendant le scénario, dans un autre terminal :

```bash
dotnet run --project Polyveroo/Polyveroo.TrackingClient -- --drivers          # nouvelles missions, côté livreurs
dotnet run --project Polyveroo/Polyveroo.TrackingClient -- --job <jobId>      # côté client : attend l'acceptation puis suit la livraison
dotnet run --project Polyveroo/Polyveroo.TrackingClient -- <followId>         # suivi d'une livraison déjà acceptée
```

Les tests (aucun service, broker ni base à lancer, ils utilisent SQLite en mémoire) :

```bash
dotnet test Polyveroo/Polyveroo.slnx
dotnet test gateway/Gateway.slnx      # passerelle : routes, accès par rôle, traduction REST -> SOAP
```

Les tests Polyveroo sont aussi lancés par GitHub Actions sur chaque push et pull request vers `develop` et `main`.

## Lancer PolyMiam complet (front, passerelle, COO)

Le front PolyMiam (`front-end`, port 8083) et la passerelle (`gateway`, port 8080, Keycloak pour la connexion) relient ces services
au backend du COO (STEATS, en Java). Prérequis : Docker, SDK .NET 10, JDK 21 et Maven 3.9+, curl et openssl, et le dépôt du COO
cloné à côté de celui-ci (`../coo-si4-26-27-coo-steats-group-2`, sinon `COO_DIR=/chemin/du/coo` devant la commande).

```bash
./gateway/launch.sh start          # Docker (ActiveMQ, PostgreSQL, Keycloak), les 6 services PS7, le COO, le front et la passerelle
./gateway/launch.sh demo --yes     # avant une présentation : bases remises à zéro puis tout relancé
./gateway/launch.sh stop
```

- Site : http://localhost:8080 ; espace livreur : http://localhost:8080/pages/livreur/ (leo, ines) ; espace campus : http://localhost:8080/pages/campus/ (admin-campus).
- Comptes de test : alice, bob, chloe, resto, admin-campus, leo, ines. Les mots de passe sont dans `gateway/.env`, créé au premier lancement et jamais commité.
- `--auto` après `start` ou `demo` : un livreur automatique accepte et livre chaque commande. `./gateway/launch.sh help` pour les autres commandes.

## Clés API

En développement, le calcul d'itinéraire utilise par défaut une estimation locale sans clé API. Pour utiliser les trajets réels et les vélos, configurer les clés personnelles dans le terminal, depuis la racine du dépôt :

```powershell
dotnet user-secrets set "OpenRouteService:Enabled" "true" --project Polyveroo/Polyveroo.RoutingService
dotnet user-secrets set "OpenRouteService:ApiKey" "VOTRE_CLE_ORS" --project Polyveroo/Polyveroo.RoutingService
dotnet user-secrets set "JCDecaux:ApiKey" "VOTRE_CLE_JCDECAUX" --project Polyveroo/Polyveroo.JCDecauxProxyService
```

Redémarrer les services après modification. La clé JCDecaux est nécessaire pour interroger les stations ; sans elle, le proxy démarre mais ses appels aux stations échouent. Les secrets restent locaux et ne doivent pas être ajoutés au dépôt. Pour revenir à l'estimation locale : `dotnet user-secrets remove "OpenRouteService:Enabled" --project Polyveroo/Polyveroo.RoutingService`.

#### Service de messagerie:

Console accessible a : localhost:8161/
mdp / users `A demander a l'équipe`

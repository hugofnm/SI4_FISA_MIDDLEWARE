# Projet Backend — Delivery Service

> **Nom de l'app :** Polyveroo  
> **Cours :** Middleware / SOC — PS7  
> **Contexte :** projet de service de livraison pour JCDecaux  
> **Source :** `03_BE_project.pdf` (6 pages)  
> **Nature du projet :** développement backend, sans interface utilisateur pour le moment

## 1. Présentation générale

L'objectif du projet est de développer **un service de livraison écoresponsable** pour JCDecaux. L'équipe doit concevoir les services backend permettant de demander une livraison, d'en connaître le prix et le délai estimé, de la proposer à des livreurs, puis d'en suivre la progression.

La particularité du projet est que les livreurs ne peuvent se déplacer **qu'à pied ou à l'aide de vélos JCDecaux**. Les déplacements motorisés ne font donc pas partie des moyens de transport autorisés.

Le travail porte sur les **services web et leurs interactions** : aucune interface graphique n'est à développer à ce stade.

## 2. Fonctionnalités attendues

Le système doit couvrir trois grands besoins :

1. **Établir des devis** : calculer et retourner un prix ainsi qu'un délai estimé pour une demande de livraison.
2. **Gérer les livreurs et les missions** : rendre les livraisons disponibles, permettre leur consultation et leur acceptation, et tenir compte de la disponibilité des livreurs.
3. **Suivre les livraisons** : transmettre les informations permettant un suivi en direct, notamment lorsque le livreur met à jour sa position.

Le service doit également obtenir des itinéraires adaptés à la marche et au vélo et envisager le **regroupement de plusieurs livraisons** lorsqu'il est compatible avec les délais. Pour les itinéraires, l'équipe a choisi d'utiliser **l'API OpenRouteService** afin de récupérer les trajets, distances et durées estimées sans développer elle-même les algorithmes de calcul d'itinéraire ou de temps de parcours.

## 3. Déroulement du service : les six scénarios

### Scénario 1 — Demande de livraison et création d'un devis

Un client demande une livraison. Le backend calcule puis retourne un **devis** indiquant :

- le **prix** de la livraison ;
- le **temps de livraison estimé**.

Ce calcul doit tenir compte de plusieurs facteurs :

- la **distance** à parcourir, obtenue via **OpenRouteService** ;
- la **quantité d'articles**, ou leur **poids** ou leur **volume** (le critère exact reste à choisir) ;
- la **disponibilité des livreurs** ;
- le **degré d'urgence** de la demande.

**Résultat attendu :** un devis utilisable pour accepter ou refuser la proposition.

### Scénario 2 — Acceptation d'un devis

Lorsqu'un client accepte le devis :

1. Le backend génère une **proposition de mission** destinée aux livreurs, contenant notamment un **identifiant**, une **distance** et un **prix**.
2. Il déclenche un événement **`New Delivery Job`** signalant la nouvelle livraison.
3. Le système attend qu'un livreur accepte la mission.
4. Il retourne ensuite au client les **informations nécessaires au suivi en direct** de sa livraison.

**Résultat attendu :** une mission de livraison proposée aux livreurs, puis des informations de suivi après acceptation.

### Scénario 3 — Consultation d'une mission par un livreur

Un livreur demande les détails d'une mission disponible. Le backend calcule alors le **trajet le plus rapide**, en considérant :

- les déplacements **à pied** ou **à vélo JCDecaux**, dont les itinéraires et durées estimées sont fournis par **OpenRouteService** ;
- la possibilité de **regrouper d'autres livraisons** qui attendent leur prise en charge ;
- la possibilité pour un livreur **déjà en livraison** d'ajouter cette mission à sa tournée, **si les délais le permettent**.

**OpenRouteService prend en charge le calcul des itinéraires, des distances et des temps de trajet estimés.** Le backend n'a donc pas à implémenter ces calculs. En revanche, il doit toujours comparer les parcours possibles et décider si une nouvelle mission peut s'insérer dans une tournée existante tout en respectant les délais.

**Résultat attendu :** des informations de trajet et de faisabilité permettant au livreur d'évaluer la mission.

### Scénario 4 — Acceptation d'une mission par un livreur

Quand un livreur accepte une mission :

1. Le backend génère un **identifiant de suivi** (`Delivery Follow Id`).
2. Il crée une **file de messages ou un sujet de publication** (*queue/topic*) pour les événements de cette livraison.
3. Il déclenche un événement **`Job Accepted`**.

**Résultat attendu :** une mission prise en charge et un mécanisme de suivi associé.

### Scénario 5 — Mise à jour de la position du livreur

Pendant la livraison, le livreur transmet sa **position courante**.

Le backend émet alors un **nouvel événement** dans la file ou le sujet correspondant à la livraison. Ce mécanisme doit permettre aux composants concernés de recevoir les mises à jour nécessaires au suivi.

**Résultat attendu :** une information de position diffusée via le système de messagerie.

### Scénario 6 — Fin de livraison et nettoyage

Lorsque la livraison est terminée, le backend doit réaliser un **nettoyage** (*cleanup*).

Le sujet ne précise pas exactement les opérations à exécuter. Il faudra donc déterminer les ressources temporaires, abonnements ou autres éléments à libérer, sans perdre les données qui devraient éventuellement être conservées.

**Résultat attendu :** une livraison terminée et des ressources associées correctement gérées.

## 4. Vue d'ensemble du fonctionnement

```mermaid
flowchart TD
    A[Demande de livraison] --> B[Calcul du devis : prix + délai]
    B --> C{Devis accepté ?}
    C -- Non --> D[Fin de la demande]
    C -- Oui --> E[Création d'une proposition de mission]
    E --> F[Événement : New Delivery Job]
    F --> G[Consultation + itinéraires et durées via OpenRouteService]
    G --> H{Mission acceptée par un livreur ?}
    H -- Non --> I[Mission en attente]
    I --> G
    H -- Oui --> J[Identifiant de suivi + queue/topic]
    J --> K[Événement : Job Accepted]
    K --> L[Mises à jour de position]
    L --> M[Fin de livraison]
    M --> N[Nettoyage des ressources]
```

Ce schéma **synthétise les six scénarios**. Les éventuels cas d'échec, expirations, annulations et règles de nouvelle attribution ne sont pas décrits dans le sujet et restent à définir si nécessaire.

## 5. Contraintes techniques obligatoires

| Élément | Contrainte du sujet |
|---|---|
| **Langage** | C# |
| **Type d'application** | Serveurs de services web |
| **Hébergement** | Auto-hébergé (*self-hosted*) |
| **Framework de services** | CoreWCF |
| **Découpage** | Un rôle ou une fonctionnalité par service web |
| **Cache** | Mettre en place un cache pour les requêtes répétitives |
| **Événements** | Utiliser une approche orientée messages (*MoM*, *Message-oriented Middleware*) pour les scénarios marqués d'un astérisque ; les précisions sont annoncées pour une séance ultérieure |

### Séparation des services

Le sujet impose de **séparer les responsabilités** plutôt que de placer toutes les fonctionnalités dans un seul service. Le découpage exact est à décider et à justifier.

À titre d'**exemple d'organisation possible**, et non de liste imposée par le sujet :

- **QuoteService** : calcul des devis, prix et délais.
- **DriverService** : informations et disponibilité des livreurs.
- **DeliveryJobService** : création, consultation et acceptation des missions.
- **RoutingService** : intégration de l'API OpenRouteService, récupération des itinéraires/distances/durées et évaluation du regroupement de livraisons.
- **TrackingService** : création du suivi et gestion des mises à jour de position.

La répartition de la messagerie et du nettoyage entre ces services devra être précisée dans l'architecture retenue.

### API d'itinéraires : OpenRouteService

**Choix de l'équipe (ajouté au document, non imposé par les diapositives) :** utiliser l'API **OpenRouteService** pour obtenir les trajets, les distances et les **durées de déplacement estimées** en fonction du mode de transport.

- **À pied** : utiliser le profil piéton.
- **À vélo JCDecaux** : utiliser un profil cyclable adapté.
- **Pour les devis** : exploiter les distances et durées retournées par l'API comme entrées du calcul du prix et du délai annoncé au client.
- **Pour les missions et les tournées** : interroger l'API pour les trajets envisagés, y compris les étapes de plusieurs livraisons, puis comparer les possibilités en fonction des contraintes métier.

Ainsi, **aucun algorithme maison de calcul d'itinéraire ni de durée de trajet n'est nécessaire**. Le backend conserve toutefois la responsabilité de choisir l'ordre des livraisons, de gérer la disponibilité des livreurs et de vérifier le respect des échéances. Le temps total annoncé peut donc aussi dépendre d'autres facteurs que le seul temps de déplacement fourni par l'API.

### Communication événementielle

Plusieurs actions reposent sur des événements et des **queues/topics** :

- publication d'une nouvelle mission : `New Delivery Job` ;
- acceptation d'une mission : `Job Accepted` ;
- publication des nouvelles positions d'un livreur ;
- création d'un canal dédié pour le suivi d'une livraison.

La technologie de messagerie concrète, le format des messages et leur cycle de vie **ne sont pas spécifiés** dans les diapositives. Il ne faut pas supposer qu'un broker particulier est imposé.

### Mise en cache

Un **cache est obligatoire** pour traiter les requêtes répétitives et éviter des recalculs inutiles.

L'équipe devra expliquer :

- **quelles requêtes** méritent d'être mises en cache ;
- **combien de temps** leurs résultats restent valables ;
- comment éviter de renvoyer des informations devenues obsolètes.

Les durées de validité ne sont pas fournies : elles sont à proposer et à justifier.

## 6. Choix de conception à justifier

Le projet ne consiste pas seulement à faire fonctionner les services : il faut aussi **expliquer les décisions techniques et métier**.

### Architecture des services web

Définir les responsabilités de chaque service, les données échangées et les interactions entre services. Justifier le découpage choisi.

### Politique tarifaire

Expliquer comment le prix du devis est calculé en fonction des critères demandés (distance, quantité/poids/volume, disponibilité et urgence). **Aucune formule de tarification n'est fournie** ; elle doit être conçue.

### Recherche du trajet le plus rapide

Justifier le **recours à OpenRouteService** pour récupérer les itinéraires et les temps de trajet à pied ou à vélo plutôt que d'implémenter ces calculs. Expliquer ensuite comment le backend compare les possibilités de **regroupement de plusieurs livraisons dans une même tournée** et vérifie les contraintes de délai. **Le recours à cette API est une décision ajoutée par l'équipe, non une obligation indiquée dans le PDF.**

### Politique de cache

Identifier les requêtes répétitives, fixer leur durée de conservation et justifier les règles de rafraîchissement ou d'invalidation.

## 7. Points encore ouverts

Les diapositives laissent plusieurs choix à clarifier pendant la conception :

- La **formule exacte** de calcul des prix et des délais.
- Le choix entre **nombre d'articles, poids ou volume** pour évaluer une livraison.
- Les **règles de sélection et d'ordonnancement des trajets** fournis par OpenRouteService, ainsi que le regroupement des missions (le calcul des itinéraires et des durées est délégué à l'API).
- Le découpage final des **services CoreWCF**.
- Le système de **messagerie orientée messages (MoM)** et ses modalités techniques, annoncés pour la séance suivante.
- Les **données à mettre en cache**, leurs durées de validité et leurs règles d'invalidation.
- Les opérations concrètes de **nettoyage** après livraison.
- L'emplacement du **dépôt Git**, encore présenté comme une question dans le sujet : dépôt de conception existant, autre GitHub Classroom ou dépôt privé propre à l'équipe.

Il s'agit de **décisions restant à prendre**, pas d'exigences déjà fixées.

## 8. Résumé

Le projet **Delivery Service** est un backend de livraison verte, conçu dans le contexte de JCDecaux. Il doit couvrir tout le cycle d'une livraison :

**Demande → Devis → Acceptation du devis → Proposition de mission → Acceptation par un livreur → Suivi de position → Livraison terminée → Nettoyage.**

La difficulté principale réside dans la coordination de **plusieurs services web C# auto-hébergés avec CoreWCF**, le calcul de devis et l'organisation de tournées réalistes en s'appuyant sur **OpenRouteService pour les itinéraires et durées de déplacement**, la **communication événementielle** pour le suivi et le **cache** pour optimiser les requêtes fréquentes. Les choix d'architecture, de tarification, de routage et de mise en cache devront être documentés et justifiés.

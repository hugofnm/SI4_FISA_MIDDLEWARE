# Contributing

Ce repository repose sur une stratégie de développement basée sur des
milestones.

## Backlog

Une milestone est créée chaque semaine afin de regrouper toutes les nouvelles issues de la semaine. Son contenu correspond globalement aux tâches du TD, reformulées pour le TD de la semaine en cours.

Chaque milestone respecte la convention de nommage suivante :

```text
[WEEK X] Titre de la milestone
```

Chaque issue doit :

- être rattachée à la milestone de la semaine ;
- avoir un titre explicite ;
- contenir une description détaillée avec la consigne et, si possible, le document de référence de la tâche ;
- posséder un label, un type et une priorité ;
- avoir une priorité définie par rapport aux autres tâches de la même milestone.

Lorsqu'une issue passe dans la colonne `In progress`, la personne qui commence à travailler dessus doit se l'assigner.

Avant de commencer une tâche, il faut consulter la section `Development` de l'issue et vérifier si une branche lui est déjà liée. Si elle existe, cette branche doit être utilisée. Sinon, la branche doit être créée et référencée directement depuis cette section de l'issue : elle ne doit pas être créée uniquement en local puis poussée sur le dépôt. Ce fonctionnement permet de repérer les travaux existants et de regrouper, lorsque cela est pertinent, les tâches similaires ou portant sur un même sujet.

## Structure des branches

### `main`

*Branche de production. Chaque pull request fusionnée dans cette branche représente une nouvelle version testée et fonctionnelle du projet.*

Cette branche est en lecture seule. 

Seul un pull request permet de modifier cette branche.

Afin de valider un pull request vers cette branche,
tous les tests doivent passer (`dotnet build` puis `dotnet test` sur `Polyveroo/Polyveroo.slnx`)
grâce à GitHub Actions, puis deux reviewers doivent valider 
les modifications.

**↑**

### `develop`

*Branche d'intégration précédant la production. Elle regroupe les modifications de chacun, permet de résoudre les conflits et de vérifier que l'application fonctionne toujours dans son ensemble.*

Cette branche est semi-verrouillée.

Un pull request ou un force push permettent 
de modifier cette branche.

Afin de valider un pull request vers cette branche,
tous les tests doivent passer (`dotnet build` puis `dotnet test` sur `Polyveroo/Polyveroo.slnx`)
grâce à GitHub Actions, puis un seul reviewer doit valider
les modifications.

**↑**

### `<type de modification>/<sujet traité>`

Cette branche est open.

N'importe qui peut modifier cette branche.

Aucun test n'est effectué automatiquement.

Exemple : `feature/delivery` ou `fix/sync`

## Commits

L'objectif est de relier chaque commit à l'issue correspondante. Les messages de commit suivent le [Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/):

```text
<type>[optional scope]: <description> #<id de l'issue>
```

Exemples :

```text
feat: création de la classe User #67
docs: ajout du diagramme de classes #1
```

## Pull Requests (PR)

Le titre d'une pull request doit résumer clairement les modifications apportées, toujours en suivant la [convention de commit](#commits).

Exemple : `feat: ajouter une nouvelle feature`

Pour chaque pull request, les informations suivantes doivent être renseignées :

- `Labels` : ajouter les labels correspondant aux modifications apportées ;
- `Projects` : rattacher la pull request au projet concerné ;
- `Milestone` : associer la pull request à la milestone correspondante ;
- `Development` : lier toutes les issues réalisées dans la pull request.
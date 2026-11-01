# Polyveroo

Backend de livraison écoresponsable (à pied ou en vélo JCDecaux) : services web C# CoreWCF auto-hébergés.

## Prérequis

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Une clé API par service externe utilisé (voir [Clés API](#clés-api))

Toutes les commandes se lancent depuis la racine du dépôt (`SI4_FISA_MIDDLEWARE/`).

## Compiler

```bash
dotnet build Polyveroo/Polyveroo.slnx
```

## Lancer les tests

```bash
dotnet test Polyveroo/Polyveroo.slnx
```

## Lancer un service

```bash
dotnet run --project Polyveroo/Polyveroo.JCDecauxProxyService
```

Chaque service est un processus à part : pour tout lancer, un terminal par service
(ou une configuration de lancement multiple dans Rider / Visual Studio).

Pour appeler un service à la main : importer sa collection Postman depuis [`postman/`](postman/)
(variable `baseUrl` = adresse du service, chaque requête a ses tests dans l'onglet Tests).

| Service | Responsable | Adresse | WSDL |
|---|---|---|---|
| JCDecauxProxyService | Raphaël | `http://localhost:5034/JCDecauxProxyService.svc` | [?wsdl](http://localhost:5034/JCDecauxProxyService.svc?wsdl) |
| QuoteService | Swann | _à définir_ | |
| JobService | | _à définir_ | |
| DriverService | Luc | _à définir_ | |
| RoutingService | Hugo | _à définir_ | |
| TrackingService | Tom | _à définir_ | |

## Clés API

Les clés ne sont **jamais** commitées (ni dans `appsettings.json`, ni ailleurs).
Chacun les stocke en local avec `dotnet user-secrets`, lu automatiquement en `Development` :

```bash
dotnet user-secrets set "JCDecaux:ApiKey" "<VOTRE_CLE_JCDECAUX>" --project Polyveroo/Polyveroo.JCDecauxProxyService
```

| Clé | Service | Où l'obtenir |
|---|---|---|
| `JCDecaux:ApiKey` | JCDecauxProxyService | https://developer.jcdecaux.com |
| `<SECTION>:ApiKey` | RoutingService | https://openrouteservice.org/dev |

Alternative sans user-secrets : variable d'environnement, `__` remplace `:` (ex. `JCDecaux__ApiKey`).

## Structure

| Projet | Rôle |
|---|---|
| `Polyveroo.SharedLibrary` | Contrats, modèles, événements, `Cache<T>` partagés ([README](Polyveroo.SharedLibrary/README.md)) |
| `Polyveroo.<Nom>Service` | Un projet par service web |

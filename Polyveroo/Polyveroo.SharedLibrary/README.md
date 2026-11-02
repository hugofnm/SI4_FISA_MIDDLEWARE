# Polyveroo.SharedLibrary

Contrats partagés par tous les services Polyveroo

## Utilisation

À lancer une seule fois par service, depuis la racine du dépôt :

```bash
dotnet add Polyveroo/Polyveroo.MonService/Polyveroo.MonService.csproj reference Polyveroo/Polyveroo.SharedLibrary/Polyveroo.SharedLibrary.csproj
```

| Dossier | Namespace | Contenu |
|---|---|---|
| `Contracts/` | `Polyveroo.SharedLibrary.Contracts` | Interfaces des services («ServiceContract») |
| `Models/` | `Polyveroo.SharedLibrary.Models` | DTO («DataContract») : classes simples en `get; set;` |
| `Models/Enums/` | `Polyveroo.SharedLibrary.Models.Enums` | `Urgency`, `DriverStatus`, `JobStatus` |
| `Events/` | `Polyveroo.SharedLibrary.Events` | Événements du broker («EventContract») : records immuables |
| `Messaging/` | `Polyveroo.SharedLibrary.Messaging` | `IEventPublisher` et noms des destinations ActiveMQ |
| `Caching/` | `Polyveroo.SharedLibrary.Caching` | `Cache<T>` : cache mémoire avec durée de validité (TTL) |

Les objets se créent avec un initialiseur. Une propriété non renseignée garde sa valeur par défaut,
jamais `null` (`Id` généré, positions vides, listes vides, `Status = PENDING`, `ItemCount = 1`, `Urgency = NORMAL`).

```csharp
var request = new DeliveryRequest
{
    Pickup = new Position(43.6155, 7.0719, "Polytech"),
    Dropoff = new Position(43.7031, 7.2661),
    ItemCount = 2,
    Urgency = Urgency.HIGH
};
```
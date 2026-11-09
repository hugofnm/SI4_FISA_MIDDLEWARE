# QuoteService

Service CoreWCF accessible sur `http://localhost:5001/QuoteService.svc` (`?wsdl` pour le contrat).

`RequestQuote` valide la demande, récupère distance et durée auprès de RoutingService,
puis le nombre de livreurs libres auprès de DriverService. Le prix en euros est :

`(BasePrice + distanceKm × PricePerKilometer + ItemCount × PricePerItem) × facteurDisponibilité × facteurUrgence`

Les facteurs de disponibilité sont 1,30 pour 0 livreur, 1,15 pour 1 ou 2, et 1 sinon. Seuls les livreurs `AVAILABLE`
comptent : `GetAvailableDrivers` renvoie aussi ceux en livraison (`DELIVERING`, ils peuvent regrouper une mission),
mais ils ne sont pas libres tout de suite, donc ils ne baissent ni le prix ni le délai.
Les facteurs d'urgence sont 0,90 (LOW), 1 (NORMAL) et 1,30 (HIGH).
Le délai ajoute au trajet ORS 20 minutes si aucun livreur n'est disponible,
5 minutes s'il y en a 1 ou 2, ainsi que 3 minutes de préparation,
1 minute par article et 2 minutes supplémentaires pour LOW ou NORMAL.

Le devis renvoie aussi la distance de l'itinéraire (`Distance`, en mètres), reprise dans la mission avec le prix.
À l'acceptation, JobService fixe l'heure promise de la mission : maintenant + `EstimatedTime`.

Les paramètres et les adresses des trois services appelés sont dans `appsettings.json`.
Les devis sont enregistrés dans PostgreSQL (base `polyveroo_quotes`, table `quotes`, chaîne de connexion
`ConnectionStrings:Quotes`) et restent valables 15 minutes par défaut. Un devis expiré ou déjà accepté ne peut pas
créer une autre mission. Un devis accepté est gardé avec l'identifiant de sa mission ; les devis expirés jamais acceptés
sont supprimés au devis suivant. Ils survivent à un redémarrage du service.
Le cache des itinéraires est géré par RoutingService ; la disponibilité est relue
pour chaque demande afin d'éviter une information périmée.

DriverService est présent dans le dépôt et doit être lancé à l'adresse configurée.
Les erreurs de communication avec les services appelés sont retournées au client
sous forme de fautes SOAP lisibles. Une acceptation en cours empêche une seconde
acceptation du même devis (`IsBeingAccepted` est un jeton de concurrence EF Core), sans bloquer les autres devis
pendant l'appel à JobService. Si le service s'arrête pendant une acceptation, le marqueur est remis à zéro au démarrage.

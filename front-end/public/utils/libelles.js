// Libellés des valeurs renvoyées par l'API COO.

// MenuCategory
export const CATEGORIES = {
    ENTREE: "Entrées",
    PLAT_CHAUD: "Plats chauds",
    PLAT_FROID: "Plats froids",
    DESSERT: "Desserts",
    BOISSON: "Boissons"
};

// PriceRange
export const GAMMES_DE_PRIX = {
    LOW: "€",
    MEDIUM: "€€",
    HIGH: "€€€"
};

// CampusStatus
export const STATUTS_CAMPUS = {
    STUDENT: "Étudiant",
    STAFF: "Personnel du campus",
    NONE: "Hors campus"
};

// DeliveryStatus
export const STATUTS_LIVRAISON = {
    REQUESTED: "Livraison demandée",
    ACCEPTED: "Recherche d'un livreur",
    REJECTED: "Livraison refusée",
    ASSIGNED: "Livreur en route",
    AT_PICKUP: "Au restaurant",
    PICKED_UP: "En livraison",
    IN_TRANSIT: "En livraison",
    ARRIVED: "Livreur arrivé",
    DELIVERED: "Livrée",
    FAILED: "Échec de livraison",
    CANCELLED: "Annulée",
    CLOSED: "Terminée"
};

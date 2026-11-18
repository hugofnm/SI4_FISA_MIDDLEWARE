export const RESTAURANTS = [
    {
        id: "la-tavola",
        name: "La Tavola",
        pickupLocation: "8 rue Mouffetard, 75005 Paris",
        cuisineType: "Italien",
        restaurantType: "Restaurant",
        priceRange: "MEDIUM",
        rating: 4.8,
        deliveryMinutes: [25, 35],
        deliveryFee: 1.5,
        image: null
    },
    {
        id: "atelier-burger",
        name: "Atelier Burger",
        pickupLocation: "21 rue Monge, 75005 Paris",
        cuisineType: "Burgers",
        restaurantType: "Restaurant",
        priceRange: "LOW",
        rating: 4.6,
        deliveryMinutes: [20, 30],
        deliveryFee: 2,
        image: null
    },
    {
        id: "sora-sushi",
        name: "Sora Sushi",
        pickupLocation: "4 rue Cujas, 75005 Paris",
        cuisineType: "Japonais",
        restaurantType: "Restaurant",
        priceRange: "HIGH",
        rating: 4.8,
        deliveryMinutes: [30, 40],
        deliveryFee: 1.9,
        image: null
    }
];

// supplements (facultatif) vient de la maquette (écran 03) : l'API COO ne l'a pas encore.
export const CARTES = {
    "la-tavola": [
        { id: "rigatoni-truffe", name: "Rigatoni à la truffe", description: "Crème de parmesan, champignons et truffe fraîche.", price: 16.9, preparationMinutes: 15, category: "PLAT_CHAUD",
          supplements: [{ id: "parmesan", name: "Parmesan supplémentaire", price: 2 }, { id: "burrata", name: "Burrata", price: 3.5 }] },
        { id: "margherita-bufala", name: "Margherita di bufala", description: "Tomate San Marzano, mozzarella di bufala et basilic.", price: 14.5, preparationMinutes: 12, category: "PLAT_CHAUD",
          supplements: [{ id: "jambon-parme", name: "Jambon de Parme", price: 3 }, { id: "burrata", name: "Burrata", price: 3.5 }] },
        { id: "burrata", name: "Burrata crémeuse", description: "Tomates anciennes, huile d'olive et basilic.", price: 9.5, preparationMinutes: 5, category: "ENTREE" },
        { id: "tiramisu", name: "Tiramisu maison", description: "Un dessert apprécié avec les plats italiens.", price: 6.5, preparationMinutes: 2, category: "DESSERT" }
    ],
    "atelier-burger": [
        { id: "burger-classique", name: "Burger classique", description: "Bœuf, cheddar, oignons confits et sauce maison.", price: 13.9, preparationMinutes: 12, category: "PLAT_CHAUD" },
        { id: "frites", name: "Frites fraîches", description: "Pommes de terre coupées sur place.", price: 4.5, preparationMinutes: 8, category: "ENTREE" }
    ],
    "sora-sushi": [
        { id: "plateau-sora", name: "Plateau Sora", description: "Douze pièces : sushis, makis et sashimis.", price: 22.5, preparationMinutes: 15, category: "PLAT_FROID" },
        { id: "soupe-miso", name: "Soupe miso", description: "Tofu, algues wakame et ciboulette.", price: 4.2, preparationMinutes: 4, category: "ENTREE" }
    ]
};

export const CATEGORIES = {
    ENTREE: "Entrées",
    PLAT_CHAUD: "Plats chauds",
    PLAT_FROID: "Plats froids",
    DESSERT: "Desserts",
    BOISSON: "Boissons"
};

export const GAMMES_DE_PRIX = {
    LOW: "€",
    MEDIUM: "€€",
    HIGH: "€€€"
};

// Commandes de l'utilisateur, au format de l'API COO (OrderSummary et DeliveryTrackingDto).
// Les dates sont des LocalDateTime Java (sans fuseau) calculées à partir de maintenant
// pour que « en cours » et « demain » restent vrais.
function dateLocale(date) {
    const deux = nombre => String(nombre).padStart(2, "0");
    return `${date.getFullYear()}-${deux(date.getMonth() + 1)}-${deux(date.getDate())}`
        + `T${deux(date.getHours())}:${deux(date.getMinutes())}:00`;
}

function dansMinutes(minutes) {
    return dateLocale(new Date(Date.now() + minutes * 60 * 1000));
}

function demainA(heures, minutes) {
    const date = new Date();
    date.setDate(date.getDate() + 1);
    date.setHours(heures, minutes, 0, 0);
    return dateLocale(date);
}

function resume(champs) {
    const basePrice = champs.lines.reduce((total, ligne) => total + ligne.unitPrice * ligne.quantity, 0);
    const discountAmount = champs.discountAmount ?? 0;
    return {
        failureCause: null,
        paymentStatus: "SUCCESSFUL",
        ...champs,
        basePrice,
        discountAmount,
        finalPrice: basePrice - discountAmount
    };
}

// GET /api/users/{userId}/orders : commandes payées, de la plus récente à la plus ancienne.
export const COMMANDES_UTILISATEUR = [
    resume({
        orderId: "3f2b8c1e-5d47-4a9e-9c21-7b6e0d4a2841",
        orderDate: dansMinutes(-15),
        restaurantName: "La Tavola",
        lines: [
            { dishName: "Rigatoni à la truffe", unitPrice: 16.9, quantity: 1 },
            { dishName: "Margherita di bufala", unitPrice: 14.5, quantity: 1 }
        ],
        orderStatus: "REGISTERED",
        deliveryStatus: "IN_TRANSIT"
    }),
    resume({
        orderId: "a91d4e07-2c6b-4f18-8e3a-c5f9b2d12842",
        orderDate: dansMinutes(-120),
        restaurantName: "Sora Sushi",
        lines: [
            { dishName: "Plateau Sora", unitPrice: 22.5, quantity: 1 },
            { dishName: "Soupe miso", unitPrice: 4.2, quantity: 2 }
        ],
        orderStatus: "REGISTERED",
        deliveryStatus: "REQUESTED"
    }),
    resume({
        orderId: "c4e7a2b9-81f3-4d6c-a0b5-2e9d7f3c2835",
        orderDate: "2026-11-08T19:12:00",
        restaurantName: "Sora Sushi",
        lines: [
            { dishName: "Plateau Sora", unitPrice: 22.5, quantity: 1 },
            { dishName: "Soupe miso", unitPrice: 4.2, quantity: 1 }
        ],
        orderStatus: "DONE",
        deliveryStatus: "DELIVERED"
    }),
    resume({
        orderId: "5b0f9d63-e2a4-4c7b-b8f1-6a3c9e4d2829",
        orderDate: "2026-11-02T12:40:00",
        restaurantName: "Atelier Burger",
        lines: [
            { dishName: "Burger classique", unitPrice: 13.9, quantity: 1 },
            { dishName: "Frites fraîches", unitPrice: 4.5, quantity: 2 }
        ],
        discountAmount: 2,
        orderStatus: "DONE",
        deliveryStatus: "DELIVERED"
    })
];

// GET /api/orders/{orderId}/delivery : suivi de la livraison d'une commande.
export const LIVRAISONS = {
    "3f2b8c1e-5d47-4a9e-9c21-7b6e0d4a2841": {
        orderId: "3f2b8c1e-5d47-4a9e-9c21-7b6e0d4a2841",
        status: "IN_TRANSIT",
        deliveryReference: "LIV-2841",
        requestedDeliveryTime: dansMinutes(25),
        estimatedArrivalTime: dansMinutes(22),
        failureCause: null
    },
    "a91d4e07-2c6b-4f18-8e3a-c5f9b2d12842": {
        orderId: "a91d4e07-2c6b-4f18-8e3a-c5f9b2d12842",
        status: "REQUESTED",
        deliveryReference: "LIV-2842",
        requestedDeliveryTime: demainA(12, 30),
        estimatedArrivalTime: null,
        failureCause: null
    }
};

// Libellés des statuts de livraison de l'API COO (DeliveryStatus).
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

// Profil de l'utilisateur connecté. L'identité viendra de la passerelle de sécurité (type Keycloak) :
// ici, seulement les informations affichées sur la page Profil.
export const PROFIL = {
    nom: "Camille Martin",
    email: "camille.martin@email.fr",
    telephone: "06 12 34 56 78",
    libelleAdresse: "Domicile",
    adresse: "12 rue des Écoles, 75005 Paris",
    preferences: ["Végétarien", "Sans arachides"]
};

// GET /api/users : utilisateurs inscrits côté COO (UserDto). Les identifiants réels sont générés par COO.
export const UTILISATEURS = [
    { id: "6f1d3b2a-8c4e-4a7f-9b10-2e5c7d9a1a11", username: "alice", campusStatus: "STUDENT" },
    { id: "0c8e5f47-1d2b-4e93-a6c8-7b4f2e9d0b22", username: "bob", campusStatus: "STAFF" },
    { id: "9a2c6e18-4f7b-4d05-8e3a-1c9b5d7f2c33", username: "chloe", campusStatus: "NONE" }
];

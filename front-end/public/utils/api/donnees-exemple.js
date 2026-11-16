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

export const CARTES = {
    "la-tavola": [
        { id: "rigatoni-truffe", name: "Rigatoni à la truffe", description: "Crème de parmesan, champignons et truffe fraîche.", price: 16.9, preparationMinutes: 15, category: "PLAT_CHAUD" },
        { id: "margherita-bufala", name: "Margherita di bufala", description: "Tomate San Marzano, mozzarella di bufala et basilic.", price: 14.5, preparationMinutes: 12, category: "PLAT_CHAUD" },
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

// Commandes de l'utilisateur, au même format que la commande écrite par la page Devis (CLES.commandeEnCours).
// Les dates sont calculées à partir de maintenant pour que « en cours » et « demain » restent vrais.
const MINUTE = 60 * 1000;

function dansMinutes(minutes) {
    return new Date(Date.now() + minutes * MINUTE).toISOString();
}

function demainA(heures, minutes) {
    const date = new Date();
    date.setDate(date.getDate() + 1);
    date.setHours(heures, minutes, 0, 0);
    return date.toISOString();
}

function commande(champs) {
    const sousTotal = champs.lignes.reduce((total, ligne) => total + ligne.unitPrice * ligne.quantity, 0);
    return { ...champs, sousTotal, total: sousTotal + champs.fraisLivraison };
}

export const COMMANDES = [
    commande({
        id: "2841",
        numero: "2841",
        restaurantId: "la-tavola",
        restaurantNom: "La Tavola",
        lignes: [
            { dishId: "rigatoni-truffe", name: "Rigatoni à la truffe", unitPrice: 16.9, quantity: 1 },
            { dishId: "margherita-bufala", name: "Margherita di bufala", unitPrice: 14.5, quantity: 1 }
        ],
        fraisLivraison: 1.5,
        adresse: "12 rue des Écoles, 69000 Lyon",
        creneau: { type: "des-que-possible", libelle: "Dès que possible" },
        statut: "en-livraison",
        arriveeEstimee: dansMinutes(25),
        creeLe: dansMinutes(-15)
    }),
    commande({
        id: "2842",
        numero: "2842",
        restaurantId: "sora-sushi",
        restaurantNom: "Sora Sushi",
        lignes: [
            { dishId: "plateau-sora", name: "Plateau Sora", unitPrice: 22.5, quantity: 1 },
            { dishId: "soupe-miso", name: "Soupe miso", unitPrice: 4.2, quantity: 2 }
        ],
        fraisLivraison: 1.9,
        adresse: "12 rue des Écoles, 69000 Lyon",
        creneau: { type: "programme", debut: demainA(12, 30), fin: demainA(13, 0), libelle: "Demain" },
        statut: "programmee",
        creeLe: dansMinutes(-120)
    }),
    commande({
        id: "2835",
        numero: "2835",
        restaurantId: "sora-sushi",
        restaurantNom: "Sora Sushi",
        lignes: [
            { dishId: "plateau-sora", name: "Plateau Sora", unitPrice: 22.5, quantity: 1 },
            { dishId: "soupe-miso", name: "Soupe miso", unitPrice: 4.2, quantity: 1 }
        ],
        fraisLivraison: 1.9,
        adresse: "12 rue des Écoles, 69000 Lyon",
        creneau: { type: "des-que-possible", libelle: "Dès que possible" },
        statut: "livree",
        creeLe: "2026-11-08T19:12:00+01:00"
    }),
    commande({
        id: "2829",
        numero: "2829",
        restaurantId: "atelier-burger",
        restaurantNom: "Atelier Burger",
        lignes: [
            { dishId: "burger-classique", name: "Burger classique", unitPrice: 13.9, quantity: 1 },
            { dishId: "frites", name: "Frites fraîches", unitPrice: 4.5, quantity: 2 }
        ],
        fraisLivraison: 2,
        adresse: "12 rue des Écoles, 69000 Lyon",
        creneau: { type: "des-que-possible", libelle: "Dès que possible" },
        statut: "livree",
        creeLe: "2026-11-02T12:40:00+01:00"
    })
];

export const STATUTS_COMMANDE = {
    "en-attente": "Recherche d'un livreur",
    "en-livraison": "En livraison",
    programmee: "Programmée",
    livree: "Livrée",
    annulee: "Annulée"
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

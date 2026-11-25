// Exemples affichés par la page guide (composants et couleurs) : le site lui-même lit l'API COO.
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

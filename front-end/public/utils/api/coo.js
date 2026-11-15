import { appelerApi, attendre, ErreurApi, MODE_EXEMPLE } from "./client.js";
import { CARTES, RESTAURANTS } from "./donnees-exemple.js";

const PREFIXE = "/api/coo";

export async function listerRestaurants({ recherche = "", cuisines = [], gammes = [] } = {}) {
    if (MODE_EXEMPLE) {
        await attendre(150);
        const texte = recherche.trim().toLowerCase();
        return RESTAURANTS.filter(r =>
            (!texte || r.name.toLowerCase().includes(texte))
            && (cuisines.length === 0 || cuisines.includes(r.cuisineType))
            && (gammes.length === 0 || gammes.includes(r.priceRange)));
    }

    const parametres = new URLSearchParams();
    if (recherche.trim()) {
        parametres.append("q", recherche.trim());
    }
    cuisines.forEach(cuisine => parametres.append("cuisine", cuisine));
    gammes.forEach(gamme => parametres.append("priceRange", gamme));
    const requete = parametres.toString();
    return appelerApi(`${PREFIXE}/restaurants${requete ? `?${requete}` : ""}`);
}

export async function lireRestaurant(restaurantId) {
    if (MODE_EXEMPLE) {
        await attendre(100);
        const restaurant = RESTAURANTS.find(r => r.id === restaurantId);
        if (!restaurant) {
            throw new ErreurApi("Ce restaurant est introuvable.", 404);
        }
        return restaurant;
    }
    return appelerApi(`${PREFIXE}/restaurants/${encodeURIComponent(restaurantId)}`);
}

export async function lireCarte(restaurantId) {
    if (MODE_EXEMPLE) {
        await attendre(100);
        return CARTES[restaurantId] ?? [];
    }
    return appelerApi(`${PREFIXE}/restaurants/${encodeURIComponent(restaurantId)}/menu`);
}

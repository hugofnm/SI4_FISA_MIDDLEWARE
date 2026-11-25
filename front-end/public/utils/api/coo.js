import { appelerApi } from "./client.js";

const PREFIXE = "/api/coo";

function commande(orderId, suite = "") {
    return `${PREFIXE}/orders/${encodeURIComponent(orderId)}${suite}`;
}

/* ---------- Catalogue ---------- */

export function listerRestaurants({ recherche = "", cuisines = [], gammes = [] } = {}) {
    const parametres = new URLSearchParams();
    if (recherche.trim()) {
        parametres.append("q", recherche.trim());
    }
    cuisines.forEach(cuisine => parametres.append("cuisine", cuisine));
    gammes.forEach(gamme => parametres.append("priceRange", gamme));
    const requete = parametres.toString();
    return appelerApi(`${PREFIXE}/restaurants${requete ? `?${requete}` : ""}`);
}

export function lireRestaurant(restaurantId) {
    return appelerApi(`${PREFIXE}/restaurants/${encodeURIComponent(restaurantId)}`);
}

export function lireCarte(restaurantId) {
    return appelerApi(`${PREFIXE}/restaurants/${encodeURIComponent(restaurantId)}/menu`);
}

// adresses des photos, à mettre dans le src d'une <img>
export function photoRestaurant(restaurantId) {
    return `${PREFIXE}/restaurants/${encodeURIComponent(restaurantId)}/image`;
}

export function photoPlat(dishId) {
    return `${PREFIXE}/dishes/${encodeURIComponent(dishId)}/image`;
}

/* ---------- Prise de commande ---------- */

// le userId est mis par la passerelle
export function creerCommande(restaurantId) {
    return appelerApi(`${PREFIXE}/orders`, { methode: "POST", corps: { restaurantId } });
}

export function lireCommande(orderId) {
    return appelerApi(commande(orderId));
}

export function ajouterPlat(orderId, dishId) {
    return appelerApi(commande(orderId, "/dishes"), { methode: "POST", corps: { dishId } });
}

export function retirerPlat(orderId, dishId) {
    return appelerApi(commande(orderId, `/dishes/${encodeURIComponent(dishId)}`), { methode: "DELETE" });
}

// suggestions AI3* calculées par le COO pour le panier actuel du brouillon
export function lireSuggestions(orderId) {
    return appelerApi(commande(orderId, "/suggestions"));
}

export function choisirLieu(orderId, titre, adresse) {
    return appelerApi(commande(orderId, "/delivery-location"), { methode: "PUT", corps: { title: titre, location: adresse } });
}

export async function lireHeuresLivraison(orderId) {
    const reponse = await appelerApi(commande(orderId, "/delivery-times"));
    return reponse?.times ?? [];
}

export function choisirHeure(orderId, heure) {
    return appelerApi(commande(orderId, "/delivery-time"), { methode: "PUT", corps: { deliveryTime: heure } });
}

// le COO demande le devis à PS7 pour le lieu et l'heure choisis, et l'accepte lui-même au paiement
export function demanderDevisLivraison(orderId) {
    return appelerApi(commande(orderId, "/delivery-quote"), { methode: "POST" });
}

export function validerCommande(orderId) {
    return appelerApi(commande(orderId, "/validation"), { methode: "POST" });
}

// le COO annule d'abord la mission PS7 puis rembourse ; refusée (409) plus de 5 s après le paiement
// ou une fois le repas récupéré. Commande encore REGISTERED : annulation en attente de PS7
export function annulerCommande(orderId) {
    return appelerApi(commande(orderId, "/cancellation"), { methode: "POST" });
}

export function payerCommande(orderId) {
    return appelerApi(commande(orderId, "/payment"), { methode: "POST" });
}

/* ---------- Commandes passées et suivi ---------- */

export function listerCommandes(userId) {
    return appelerApi(`${PREFIXE}/users/${encodeURIComponent(userId)}/orders`);
}

// suivi relu par le COO auprès de PS7 : statut, mission, livreur, positions
export function suivreLivraison(orderId) {
    return appelerApi(commande(orderId, "/delivery"));
}

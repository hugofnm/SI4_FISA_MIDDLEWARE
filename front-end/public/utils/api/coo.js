import { appelerApi } from "./client.js";

// Service de commande du COO, via la passerelle (/api/coo/... -> /api/...).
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

/* ---------- Prise de commande ---------- */
// Ordre imposé par le COO : créer, ajouter les plats, lieu, heure, validation (prix figé), paiement.

// le userId est ajouté par la passerelle, c'est celui de la session
export function creerCommande(restaurantId) {
    return appelerApi(`${PREFIXE}/orders`, { methode: "POST", corps: { restaurantId } });
}

export function lireCommande(orderId) {
    return appelerApi(commande(orderId));
}

// un appel ajoute un exemplaire du plat ; renvoie { order, suggestions }
export function ajouterPlat(orderId, dishId) {
    return appelerApi(commande(orderId, "/dishes"), { methode: "POST", corps: { dishId } });
}

export function choisirLieu(orderId, titre, adresse) {
    return appelerApi(commande(orderId, "/delivery-location"), { methode: "PUT", corps: { title: titre, location: adresse } });
}

// heures au format du COO, sans fuseau : "2026-11-18T12:45:00"
export async function lireHeuresLivraison(orderId) {
    const reponse = await appelerApi(commande(orderId, "/delivery-times"));
    return reponse?.times ?? [];
}

export function choisirHeure(orderId, heure) {
    return appelerApi(commande(orderId, "/delivery-time"), { methode: "PUT", corps: { deliveryTime: heure } });
}

export function validerCommande(orderId) {
    return appelerApi(commande(orderId, "/validation"), { methode: "POST" });
}

// renvoie { paid, order } ; 402 si le paiement est refusé
export function payerCommande(orderId) {
    return appelerApi(commande(orderId, "/payment"), { methode: "POST" });
}

/* ---------- Commandes passées et suivi ---------- */

// commandes payées, de la plus récente à la plus ancienne (OrderSummary)
export function listerCommandes(userId) {
    return appelerApi(`${PREFIXE}/users/${encodeURIComponent(userId)}/orders`);
}

// DeliveryTrackingDto : statut, heure demandée, arrivée estimée
export function suivreLivraison(orderId) {
    return appelerApi(commande(orderId, "/delivery"));
}

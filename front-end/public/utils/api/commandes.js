import { appelerApi, attendre, ErreurApi, MODE_EXEMPLE } from "./client.js";
import { COMMANDES_UTILISATEUR, LIVRAISONS } from "./donnees-exemple.js";

// Commandes de l'utilisateur, servies par l'API COO via la passerelle.
const PREFIXE = "/api/coo";

// Commandes payées d'un utilisateur, de la plus récente à la plus ancienne (OrderSummary).
// userId : identifiant de l'utilisateur côté COO (lien avec le compte de la passerelle de sécurité à définir).
export async function listerCommandes(userId) {
    if (MODE_EXEMPLE) {
        await attendre(150);
        return structuredClone(COMMANDES_UTILISATEUR);
    }
    if (!userId) {
        throw new ErreurApi("Connectez-vous pour retrouver vos commandes.", 401);
    }
    return appelerApi(`${PREFIXE}/users/${encodeURIComponent(userId)}/orders`);
}

// Suivi de la livraison d'une commande (DeliveryTrackingDto) : heure demandée, arrivée estimée, statut.
export async function suivreLivraison(orderId) {
    if (MODE_EXEMPLE) {
        await attendre(100);
        const livraison = LIVRAISONS[orderId];
        if (!livraison) {
            throw new ErreurApi("Aucune livraison connue pour cette commande.", 404);
        }
        return structuredClone(livraison);
    }
    return appelerApi(`${PREFIXE}/orders/${encodeURIComponent(orderId)}/delivery`);
}

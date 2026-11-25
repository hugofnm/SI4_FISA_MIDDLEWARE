import { ErreurApi } from "/utils/api/client.js";
import { ajouterPlat, creerCommande, lireCommande, retirerPlat } from "/utils/api/coo.js";
import { CLES, ecrire, lire } from "/utils/stockage.js";

// le panier reste dans le navigateur ; le COO en garde une commande en brouillon au même contenu,
// qui sert à ses suggestions (AI3*) puis au devis et à la validation

export function signature(panier) {
    return JSON.stringify([panier.restaurantId, panier.lignes.map(ligne => [ligne.dishId, ligne.quantity])]);
}

// brouillon déjà créé, s'il est encore en brouillon chez ce restaurant (et à cet utilisateur)
async function brouillonExistant(restaurantId) {
    const orderId = lire(CLES.brouillon)?.orderId;
    if (!orderId) return null;
    try {
        const commande = await lireCommande(orderId);
        return commande.status === "DRAFT" && commande.restaurantId === restaurantId ? commande : null;
    } catch (cause) {
        if (cause instanceof ErreurApi && [403, 404].includes(cause.statut)) return null;
        throw cause;
    }
}

// met le brouillon du COO au contenu du panier (ajouts et retraits plat par plat) et le renvoie
export async function synchroniserBrouillon(panier) {
    let commande = await brouillonExistant(panier.restaurantId) ?? await creerCommande(panier.restaurantId);
    const voulues = new Map(panier.lignes.map(ligne => [ligne.dishId, ligne.quantity]));
    const actuelles = new Map(commande.lines.map(ligne => [ligne.dishId, ligne.quantity]));
    for (const dishId of new Set([...voulues.keys(), ...actuelles.keys()])) {
        const ecart = (voulues.get(dishId) ?? 0) - (actuelles.get(dishId) ?? 0);
        for (let fois = 0; fois < Math.abs(ecart); fois++) {
            const reponse = ecart > 0 ? await ajouterPlat(commande.id, dishId) : await retirerPlat(commande.id, dishId);
            commande = reponse.order;
        }
    }
    ecrire(CLES.brouillon, { orderId: commande.id, signature: signature(panier) });
    return commande;
}

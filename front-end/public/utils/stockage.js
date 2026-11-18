export const CLES = {
    panier: "polymiam.panier",
    // lieu de livraison choisi (id de LIEUX_LIVRAISON)
    lieu: "polymiam.lieu",
    // commande COO en brouillon pendant le devis : { orderId, signature du panier }
    brouillon: "polymiam.brouillon",
    commandeEnCours: "polymiam.commande-en-cours",
    // le COO ne garde pas le jobId PS7 : orderId -> { jobId, creeLe, lieu }
    missions: "polymiam.missions"
};

export const EVENEMENT_PANIER = "panier-modifie";
export const EVENEMENT_LIEU = "lieu-modifie";

export function lire(cle, valeurParDefaut = null) {
    try {
        const texte = localStorage.getItem(cle);
        return texte === null ? valeurParDefaut : JSON.parse(texte);
    } catch {
        return valeurParDefaut;
    }
}

export function ecrire(cle, valeur) {
    try {
        localStorage.setItem(cle, JSON.stringify(valeur));
        return true;
    } catch {
        return false;
    }
}

export function supprimer(cle) {
    try {
        localStorage.removeItem(cle);
    } catch {
    }
}

function panierVide() {
    return { restaurantId: null, restaurantNom: "", lignes: [] };
}

export function lirePanier() {
    const panier = lire(CLES.panier, panierVide());
    return Array.isArray(panier?.lignes) ? panier : panierVide();
}

function enregistrerPanier(panier) {
    ecrire(CLES.panier, panier);
    window.dispatchEvent(new CustomEvent(EVENEMENT_PANIER, { detail: panier }));
    return panier;
}

export function ajouterAuPanier(restaurant, plat, quantite = 1) {
    let panier = lirePanier();
    if (panier.restaurantId && panier.restaurantId !== restaurant.id) {
        panier = panierVide();
    }
    panier.restaurantId = restaurant.id;
    panier.restaurantNom = restaurant.name;
    const ligne = panier.lignes.find(l => l.dishId === plat.id);
    if (ligne) {
        ligne.quantity += quantite;
    } else {
        panier.lignes.push({ dishId: plat.id, name: plat.name, unitPrice: plat.price, quantity: quantite });
    }
    return enregistrerPanier(panier);
}

export function retirerDuPanier(platId) {
    const panier = lirePanier();
    const ligne = panier.lignes.find(l => l.dishId === platId);
    if (!ligne) {
        return panier;
    }
    ligne.quantity -= 1;
    panier.lignes = panier.lignes.filter(l => l.quantity > 0);
    return enregistrerPanier(panier.lignes.length === 0 ? panierVide() : panier);
}

export function viderPanier() {
    return enregistrerPanier(panierVide());
}

export function nombreArticles(panier = lirePanier()) {
    return panier.lignes.reduce((total, ligne) => total + ligne.quantity, 0);
}

export function totalPanier(panier = lirePanier()) {
    return panier.lignes.reduce((total, ligne) => total + ligne.unitPrice * ligne.quantity, 0);
}

window.addEventListener("storage", evenement => {
    if (evenement.key === CLES.panier) {
        window.dispatchEvent(new CustomEvent(EVENEMENT_PANIER, { detail: lirePanier() }));
    }
});

export function enregistrerMission(orderId, mission) {
    const missions = lire(CLES.missions, {});
    missions[orderId] = mission;
    return ecrire(CLES.missions, missions);
}

export function lireMissionLocale(orderId) {
    return lire(CLES.missions, {})?.[orderId] ?? null;
}

// lieu de livraison préféré, affiché dans l'en-tête et proposé en premier au devis
export function choisirLieuPrefere(lieuId) {
    ecrire(CLES.lieu, lieuId);
    window.dispatchEvent(new CustomEvent(EVENEMENT_LIEU, { detail: lieuId }));
}

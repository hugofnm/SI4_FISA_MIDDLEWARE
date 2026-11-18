import { lireRestaurant } from "/utils/api/coo.js";
import { ErreurApi } from "/utils/api/client.js";
import { formaterCreneau, formaterDate, formaterPrix } from "/utils/format.js";
import { ADRESSE_PAR_DEFAUT, PAGES } from "/utils/site.js";
import { CLES, ecrire, lire, lirePanier, totalPanier, viderPanier } from "/utils/stockage.js";

const chargement = document.getElementById("devis-chargement");
const erreur = document.getElementById("devis-erreur");
const formulaire = document.getElementById("formulaire-devis");
const confirmation = document.getElementById("devis-confirme");
const erreurValidation = document.getElementById("erreur-validation");
let fraisLivraison = null;
let creneau = null;
let panierAffiche = null;

document.getElementById("lien-retour-erreur").href = PAGES.panier;
document.getElementById("lien-modifier-creneau").href = PAGES.panier;
document.getElementById("lien-accueil").href = PAGES.accueil;
document.getElementById("lien-suivi").href = PAGES.suivi;

function afficherErreur(texte) {
    chargement.hidden = true;
    formulaire.hidden = true;
    erreur.hidden = false;
    document.getElementById("texte-erreur").textContent = texte;
}

function lireCreneau() {
    const valeur = new URLSearchParams(location.search).get("creneau");
    if (!valeur || valeur === "des-que-possible") {
        return { type: "des-que-possible", libelle: "Dès que possible" };
    }
    const debut = new Date(valeur);
    if (Number.isNaN(debut.getTime()) || debut.getTime() <= Date.now()) {
        return { type: "des-que-possible", libelle: "Dès que possible" };
    }
    const fin = new Date(debut.getTime() + 30 * 60 * 1000);
    return {
        type: "programme",
        debut: debut.toISOString(),
        fin: fin.toISOString(),
        libelle: `${formaterDate(debut)} · ${formaterCreneau(debut, fin)}`
    };
}

function afficherArticles(panier) {
    const liste = document.getElementById("liste-articles");
    liste.replaceChildren();
    for (const ligne of panier.lignes) {
        const item = document.createElement("li");
        const nom = document.createElement("span");
        nom.textContent = `${ligne.quantity} × ${ligne.name}`;
        const prix = document.createElement("strong");
        prix.textContent = formaterPrix(ligne.quantity * ligne.unitPrice);
        item.append(nom, prix);
        liste.append(item);
    }
}

async function preparerDevis() {
    const panier = lirePanier();
    if (panier.lignes.length === 0 || !panier.restaurantId) {
        afficherErreur("Votre panier est vide. Ajoutez des plats avant de demander un devis.");
        return;
    }

    try {
        const restaurant = await lireRestaurant(panier.restaurantId);
        if (typeof restaurant.deliveryFee !== "number" || !Number.isFinite(restaurant.deliveryFee) || restaurant.deliveryFee < 0) {
            afficherErreur("Les frais de livraison ne sont pas disponibles pour ce restaurant.");
            return;
        }
        fraisLivraison = Number(restaurant.deliveryFee);
        panierAffiche = JSON.stringify(panier);
        creneau = lireCreneau();
        document.getElementById("nom-restaurant").textContent = panier.restaurantNom || restaurant.name;
        document.getElementById("creneau-demande").textContent = creneau.libelle;
        document.getElementById("adresse").value = lire(CLES.utilisateur)?.adresse ?? ADRESSE_PAR_DEFAUT;
        document.getElementById("prix-repas").textContent = formaterPrix(totalPanier(panier));
        document.getElementById("prix-livraison").textContent = formaterPrix(fraisLivraison);
        document.getElementById("prix-total").textContent = formaterPrix(totalPanier(panier) + fraisLivraison);
        afficherArticles(panier);
        chargement.hidden = true;
        formulaire.hidden = false;
    } catch (cause) {
        afficherErreur(cause instanceof ErreurApi ? cause.message : "Une erreur inattendue est survenue.");
    }
}

formulaire.addEventListener("submit", evenement => {
    evenement.preventDefault();
    erreurValidation.hidden = true;
    const adresse = document.getElementById("adresse").value.trim();
    if (!adresse) {
        const champ = document.getElementById("adresse");
        champ.setCustomValidity("Indiquez une adresse de livraison.");
        champ.reportValidity();
        champ.setCustomValidity("");
        return;
    }

    const panier = lirePanier();
    if (panier.lignes.length === 0 || fraisLivraison === null || JSON.stringify(panier) !== panierAffiche) {
        erreurValidation.textContent = "Le panier a changé. Retournez au panier avant de valider le devis.";
        erreurValidation.hidden = false;
        return;
    }

    const commande = {
        id: String(Date.now()),
        restaurantId: panier.restaurantId,
        restaurantNom: panier.restaurantNom,
        lignes: panier.lignes,
        sousTotal: totalPanier(panier),
        fraisLivraison,
        total: totalPanier(panier) + fraisLivraison,
        adresse,
        instructions: document.getElementById("instructions").value.trim(),
        creneau,
        statut: "en-attente",
        creeLe: new Date().toISOString(),
        simulation: true
    };
    if (!ecrire(CLES.commandeEnCours, commande)) {
        erreurValidation.textContent = "Impossible d’enregistrer la demande sur cet appareil. Réessayez.";
        erreurValidation.hidden = false;
        return;
    }

    viderPanier();
    formulaire.hidden = true;
    confirmation.hidden = false;
    document.getElementById("titre-confirme").focus();
});

preparerDevis();

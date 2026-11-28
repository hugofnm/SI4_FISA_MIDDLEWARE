import { ErreurApi } from "/utils/api/client.js";
import { lireCompte } from "/utils/api/compte.js";
import {
    choisirHeure, choisirLieu, demanderDevisLivraison, lireHeuresLivraison, payerCommande, suivreLivraison, validerCommande
} from "/utils/api/coo.js";
import { signature, synchroniserBrouillon } from "/utils/brouillon.js";
import { formaterCreneauLivraison, formaterDate, formaterPoids, formaterPrix } from "/utils/format.js";
import { LIEUX_LIVRAISON, lieuParId } from "/utils/lieux.js";
import { PAGES } from "/utils/site.js";
import { choisirLieuPrefere, CLES, ecrire, lire, lirePanier, supprimer, viderPanier } from "/utils/stockage.js";
import { creerCarteLieux, creerChoixPlusTard, creneauxLivraison } from "/pages/devis/livraison.js";

// un devis qui expire dans moins de 30 s est redemandé avant de payer (même marge que le COO)
const MARGE_DEVIS = 30_000;


const chargement = document.getElementById("devis-chargement");
const erreur = document.getElementById("devis-erreur");
const formulaire = document.getElementById("formulaire-devis");
const confirmation = document.getElementById("devis-confirme");
const erreurValidation = document.getElementById("erreur-validation");
const choixLieu = document.getElementById("lieu");
const listeHeures = document.getElementById("liste-heures");
const messageHeures = document.getElementById("message-heures");
const boutonApprouver = document.getElementById("bouton-approuver");
const montrerLieu = creerCarteLieux(document.getElementById("carte-lieu"), document.getElementById("carte-lieu-secours"));

// début du refus de PS7 quand aucun livreur n'est en ligne près du restaurant
const AUCUN_LIVREUR = "Aucun livreur disponible";

let panier = null;
let commande = null;
let devisLivraison = null;
let commandeValidee = false;
let version = 0;

document.getElementById("lien-retour-erreur").href = PAGES.panier;
document.getElementById("lien-modifier-panier").href = PAGES.panier;
document.getElementById("lien-accueil").href = PAGES.accueil;

function message(cause) {
    return cause instanceof ErreurApi ? cause.message : "Une erreur inattendue est survenue.";
}

function element(balise, classe, texte) {
    const noeud = document.createElement(balise);
    if (classe) noeud.className = classe;
    if (texte !== undefined) noeud.textContent = texte;
    return noeud;
}

function afficherErreur(texte) {
    chargement.hidden = true;
    formulaire.hidden = true;
    erreur.hidden = false;
    document.getElementById("texte-erreur").textContent = texte;
}

function afficherErreurValidation(texte) {
    erreurValidation.textContent = texte;
    erreurValidation.hidden = !texte;
}

/* ---------- Lieu, heures et devis de livraison ---------- */

function lieuChoisi() {
    return lieuParId(choixLieu.value);
}

function libelleJour(valeur) {
    const date = new Date(valeur);
    const aujourdhui = new Date();
    return date.toDateString() === aujourdhui.toDateString() ? "Aujourd’hui" : formaterDate(date);
}

function creerHeure(heure, cochee) {
    const option = element("label", "devis-heure");
    const saisie = element("input");
    saisie.type = "radio";
    saisie.name = "heure";
    saisie.value = heure;
    saisie.checked = cochee;
    const texte = element("span");
    texte.append(element("strong", "", formaterCreneauLivraison(heure)), element("small", "", libelleJour(heure)));
    option.append(saisie, texte);
    return option;
}

function afficherHeures(heures) {
    const creneaux = creneauxLivraison(heures);
    listeHeures.replaceChildren(...creneaux.map((heure, index) => creerHeure(heure, index === 0)));
    const plusTard = creerChoixPlusTard(creneaux, creerHeure);
    if (plusTard) listeHeures.append(plusTard);
    messageHeures.textContent = creneaux.length === 0
        ? "Le restaurant ne propose plus de créneau de livraison aujourd’hui."
        : "Créneaux proposés selon la préparation du restaurant et la livraison.";
}

function heureChoisie() {
    return listeHeures.querySelector("input:checked")?.value ?? null;
}

// avant la validation le COO ne donne aucune réduction ; après, finalPrice est le prix du repas promotion déduite
function afficherPromotion() {
    const reduction = commandeValidee ? commande.discountAmount : 0;
    document.getElementById("ligne-promotion").hidden = !(reduction > 0);
    document.getElementById("libelle-promotion").textContent = `Promotion « ${commande?.appliedPromotion ?? ""} »`;
    document.getElementById("prix-promotion").textContent = `−${formaterPrix(reduction)}`;
    document.getElementById("libelle-total").textContent = commandeValidee ? "Total à payer" : "Total";
    if (commandeValidee) {
        document.getElementById("note-promotion").textContent = reduction > 0
            ? `Promotion appliquée : vous économisez ${formaterPrix(reduction)}. Confirmez pour payer.`
            : "Aucune promotion ne s’applique à cette commande. Confirmez pour payer.";
    }
}

function afficherPrix(enCours = false) {
    const repas = commande?.basePrice ?? 0;
    const repasAPayer = commandeValidee ? commande.finalPrice : repas;
    document.getElementById("prix-repas").textContent = formaterPrix(repas);
    afficherPromotion();
    document.getElementById("prix-livraison").textContent = devisLivraison ? formaterPrix(devisLivraison.price)
        : enCours ? "Calcul…" : "Indisponible";
    document.getElementById("prix-total").textContent = devisLivraison ? formaterPrix(repasAPayer + Number(devisLivraison.price)) : "—";
    document.getElementById("poids-livraison").textContent = devisLivraison ? formaterPoids(devisLivraison.weight) : "—";
    document.getElementById("ligne-delai").hidden = !devisLivraison;
    document.getElementById("delai-livraison").textContent = devisLivraison ? `${devisLivraison.estimatedMinutes} min` : "";
    boutonApprouver.disabled = !devisLivraison || !heureChoisie();
}

async function changerLieu() {
    const numero = ++version;
    const lieu = lieuChoisi();
    choisirLieuPrefere(lieu.id);
    document.getElementById("adresse-lieu").textContent = lieu.adresse;
    montrerLieu(lieu);
    afficherErreurValidation("");
    devisLivraison = null;
    listeHeures.replaceChildren();
    messageHeures.textContent = "Recherche des créneaux de livraison…";
    afficherPrix(true);

    let heures;
    try {
        commande = await choisirLieu(commande.id, lieu.titre, lieu.adresse);
        heures = await lireHeuresLivraison(commande.id);
    } catch (cause) {
        if (numero === version) {
            messageHeures.textContent = message(cause);
            afficherPrix();
        }
        return;
    }
    if (numero !== version) return;
    afficherHeures(heures);
    await changerHeure();
}

// le COO demande à PS7 le devis pour ce lieu et cette heure, et le garde pour l'accepter au paiement ;
// PS7 refuse une heure qu'il ne peut pas tenir
async function changerHeure() {
    const numero = ++version;
    const heure = heureChoisie();
    devisLivraison = null;
    afficherErreurValidation("");
    afficherPrix(Boolean(heure));
    if (!heure) return;
    try {
        if (!commandeValidee) {
            commande = await choisirHeure(commande.id, heure);
        }
        const devis = await demanderDevisLivraison(commande.id);
        if (numero !== version) return;
        devisLivraison = devis;
    } catch (cause) {
        if (numero !== version) return;
        const texte = message(cause);
        // PS7 refuse tous les devis tant qu'aucun livreur n'est en ligne : changer de créneau n'y changerait rien
        afficherErreurValidation(texte.includes(AUCUN_LIVREUR)
            ? "Aucun livreur n’est disponible pour le moment : revenez plus tard."
            : `Livraison impossible sur le créneau ${formaterCreneauLivraison(heure)} : ${texte}`);
    }
    afficherPrix();
}

/* ---------- Approbation ---------- */

// ce qu'a fait le COO après le paiement : mission créée, ou création encore en attente de PS7
function texteLivraison(livraison) {
    switch (livraison?.status) {
        case "REQUESTED":
            return "Le service de livraison n’a pas encore confirmé la course : PolyMiam réessaie automatiquement "
                + "et vous rembourse s’il ne peut pas livrer à l’heure.";
        case "REJECTED":
            return "Le service de livraison a refusé la course : une autre heure vous sera proposée, sinon la commande est remboursée.";
        case undefined:
            return "État de la livraison indisponible pour le moment : retrouvez-le dans le suivi.";
        default:
            return "";
    }
}

function afficherConfirmation(commandePayee, heure, lieu, livraison) {
    const prixLivraison = Number(devisLivraison?.price ?? 0);
    const promotion = commandePayee.discountAmount > 0
        ? ` (promotion « ${commandePayee.appliedPromotion} » : −${formaterPrix(commandePayee.discountAmount)})`
        : "";
    document.getElementById("texte-confirme").textContent =
        `Repas ${formaterPrix(commandePayee.finalPrice)}${promotion} · livraison ${formaterPrix(prixLivraison)} · total ${formaterPrix(commandePayee.finalPrice + prixLivraison)}.`;
    document.getElementById("texte-livraison-confirmee").textContent =
        `Livraison prévue sur le créneau ${formaterCreneauLivraison(heure)} (${libelleJour(heure).toLowerCase()}), ${lieu.titre}.`;

    const avertissement = document.getElementById("avertissement-livraison");
    avertissement.textContent = texteLivraison(livraison);
    avertissement.hidden = !avertissement.textContent;

    document.getElementById("lien-suivi").href = `${PAGES.suivi}?id=${encodeURIComponent(commandePayee.id)}`;
    formulaire.hidden = true;
    confirmation.hidden = false;
    document.getElementById("titre-confirme").focus();
}

formulaire.addEventListener("submit", async evenement => {
    evenement.preventDefault();
    afficherErreurValidation("");
    const heure = heureChoisie();
    const lieu = lieuChoisi();
    if (!heure || !devisLivraison) {
        afficherErreurValidation("Choisissez un créneau de livraison.");
        return;
    }
    if (signature(lirePanier()) !== signature(panier)) {
        afficherErreurValidation("Le panier a changé. Retournez au panier avant de valider la commande.");
        return;
    }
    if (Date.parse(devisLivraison.expiresAt) - Date.now() < MARGE_DEVIS) {
        await changerHeure();
        if (devisLivraison) {
            afficherErreurValidation("Le devis de livraison a expiré : voici le prix à jour, approuvez-le à nouveau.");
        }
        return;
    }

    boutonApprouver.disabled = true;
    choixLieu.disabled = true;
    let etape = "validation";
    try {
        // 1er clic : le COO applique la promotion et fige le prix, on l'affiche avant de payer
        if (!commandeValidee) {
            boutonApprouver.textContent = "Validation…";
            commande = await validerCommande(commande.id);
            commandeValidee = true;
            afficherPrix();
            return;
        }
        etape = "paiement";
        boutonApprouver.textContent = "Paiement…";
        // le COO paie, puis accepte lui-même le devis chez PS7 (création de la mission)
        const paiement = await payerCommande(commande.id);
        supprimer(CLES.brouillon);
        const livraison = await suivreLivraison(paiement.order.id).catch(() => undefined);
        ecrire(CLES.commandeEnCours, { id: paiement.order.id, restaurantNom: paiement.order.restaurantName, creeLe: new Date().toISOString() });
        viderPanier();
        afficherConfirmation(paiement.order, heure, lieu, livraison);
    } catch (cause) {
        if (cause instanceof ErreurApi && cause.statut === 402) {
            afficherErreurValidation("Le paiement a été refusé. Votre commande reste à payer : vous pouvez réessayer.");
        } else if (cause instanceof ErreurApi && cause.statut === 409 && etape === "validation") {
            afficherErreurValidation(`${cause.message}. Choisissez un autre créneau.`);
            changerLieu();
        } else {
            afficherErreurValidation(message(cause));
        }
    } finally {
        choixLieu.disabled = commandeValidee;
        // la commande validée garde son heure
        listeHeures.querySelectorAll("input, select").forEach(saisie => { saisie.disabled = commandeValidee; });
        boutonApprouver.textContent = commandeValidee ? "Confirmer et payer" : "Valider la commande";
        boutonApprouver.disabled = !devisLivraison || !heureChoisie();
    }
});

listeHeures.addEventListener("change", changerHeure);
choixLieu.addEventListener("change", changerLieu);

function afficherArticles() {
    document.getElementById("liste-articles").replaceChildren(...panier.lignes.map(ligne => {
        const item = element("li");
        item.append(element("span", "", `${ligne.quantity} × ${ligne.name}`),
            element("strong", "", formaterPrix(ligne.quantity * ligne.unitPrice)));
        return item;
    }));
}

async function preparerDevis() {
    panier = lirePanier();
    if (panier.lignes.length === 0 || !panier.restaurantId) {
        afficherErreur("Votre panier est vide. Ajoutez des plats avant de valider la commande.");
        return;
    }

    try {
        await lireCompte();
        commande = await synchroniserBrouillon(panier);
    } catch (cause) {
        if (!(cause instanceof ErreurApi && cause.statut === 401)) {
            afficherErreur(message(cause));
        }
        return;
    }

    const prefere = lieuParId(lire(CLES.lieu)).id;
    choixLieu.replaceChildren(...LIEUX_LIVRAISON.map(lieu => {
        const option = new Option(lieu.titre, lieu.id);
        option.selected = lieu.id === prefere;
        return option;
    }));
    document.getElementById("nom-restaurant").textContent = commande.restaurantName ?? panier.restaurantNom;
    afficherArticles();
    afficherPrix();
    chargement.hidden = true;
    formulaire.hidden = false;
    await changerLieu();
}

preparerDevis();

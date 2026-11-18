import { ErreurApi } from "/utils/api/client.js";
import { lireCompte } from "/utils/api/compte.js";
import {
    ajouterPlat, choisirHeure, choisirLieu, creerCommande, lireCommande, lireHeuresLivraison, lireRestaurant,
    payerCommande, validerCommande
} from "/utils/api/coo.js";
import { accepterDevisLivraison, demanderDevisLivraison } from "/utils/api/ps7.js";
import { formaterDate, formaterHeure, formaterPrix } from "/utils/format.js";
import { LIEUX_LIVRAISON, lieuParId, positionLivraison, positionRetrait } from "/utils/lieux.js";
import { PAGES } from "/utils/site.js";
import { choisirLieuPrefere, CLES, ecrire, enregistrerMission, lire, lirePanier, nombreArticles, supprimer, viderPanier } from "/utils/stockage.js";

// Parcours : commande COO en brouillon (plats + lieu), heures proposées par le COO, devis de livraison PS7,
// puis à l'approbation : heure, validation (prix figé), paiement, et acceptation du devis PS7 (création de la mission).

const chargement = document.getElementById("devis-chargement");
const erreur = document.getElementById("devis-erreur");
const formulaire = document.getElementById("formulaire-devis");
const confirmation = document.getElementById("devis-confirme");
const erreurValidation = document.getElementById("erreur-validation");
const choixLieu = document.getElementById("lieu");
const listeHeures = document.getElementById("liste-heures");
const messageHeures = document.getElementById("message-heures");
const boutonApprouver = document.getElementById("bouton-approuver");

let panier = null;
let restaurant = null;
let commande = null;
let devisLivraison = null;
let commandeValidee = false;
// ignore les réponses d'un ancien lieu si l'utilisateur en a choisi un autre entre-temps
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

/* ---------- Commande COO en brouillon ---------- */

function signature(contenu) {
    return JSON.stringify([contenu.restaurantId, contenu.lignes.map(ligne => [ligne.dishId, ligne.quantity])]);
}

// on reprend le brouillon si le panier n'a pas changé (rechargement de la page), sinon on en crée un
async function preparerBrouillon() {
    const brouillon = lire(CLES.brouillon);
    if (brouillon?.signature === signature(panier)) {
        try {
            const existante = await lireCommande(brouillon.orderId);
            if (existante.status === "DRAFT") {
                return existante;
            }
        } catch (cause) {
            if (!(cause instanceof ErreurApi) || ![403, 404].includes(cause.statut)) {
                throw cause;
            }
        }
    }

    let nouvelle = await creerCommande(panier.restaurantId);
    // le COO ajoute un exemplaire par appel
    for (const ligne of panier.lignes) {
        for (let exemplaire = 0; exemplaire < ligne.quantity; exemplaire++) {
            nouvelle = (await ajouterPlat(nouvelle.id, ligne.dishId)).order;
        }
    }
    ecrire(CLES.brouillon, { orderId: nouvelle.id, signature: signature(panier) });
    return nouvelle;
}

/* ---------- Lieu, heures et devis de livraison ---------- */

function lieuChoisi() {
    return lieuParId(choixLieu.value);
}

function demandeLivraison() {
    return {
        pickup: positionRetrait(restaurant),
        dropoff: positionLivraison(lieuChoisi()),
        itemCount: nombreArticles(panier),
        urgency: "NORMAL"
    };
}

function libelleJour(valeur) {
    const date = new Date(valeur);
    const aujourdhui = new Date();
    return date.toDateString() === aujourdhui.toDateString() ? "Aujourd’hui" : formaterDate(date);
}

function afficherHeures(heures) {
    listeHeures.replaceChildren(...heures.map((heure, index) => {
        const option = element("label", "devis-heure");
        const saisie = element("input");
        saisie.type = "radio";
        saisie.name = "heure";
        saisie.value = heure;
        saisie.checked = index === 0;
        const texte = element("span");
        texte.append(element("strong", "", formaterHeure(heure)), element("small", "", libelleJour(heure)));
        option.append(saisie, texte);
        return option;
    }));
    messageHeures.textContent = heures.length === 0
        ? "Le restaurant ne propose plus d’heure de livraison aujourd’hui."
        : "Heures proposées selon la préparation du restaurant et la livraison.";
}

function heureChoisie() {
    return listeHeures.querySelector("input:checked")?.value ?? null;
}

// "00:25:00" -> 25 min
function minutes(duree) {
    const [heures, minutesSeules] = String(duree ?? "").split(":").map(Number);
    return Number.isFinite(heures) && Number.isFinite(minutesSeules) ? heures * 60 + minutesSeules : null;
}

function afficherPrix() {
    const repas = commande?.basePrice ?? 0;
    document.getElementById("prix-repas").textContent = formaterPrix(repas);
    document.getElementById("prix-livraison").textContent = devisLivraison ? formaterPrix(devisLivraison.price) : "Indisponible";
    document.getElementById("prix-total").textContent = devisLivraison ? formaterPrix(repas + Number(devisLivraison.price)) : "—";

    const delai = minutes(devisLivraison?.estimatedTime);
    document.getElementById("ligne-delai").hidden = delai === null;
    document.getElementById("delai-livraison").textContent = delai === null ? "" : `${delai} min`;

    boutonApprouver.disabled = !devisLivraison || !heureChoisie();
}

async function changerLieu() {
    const numero = ++version;
    const lieu = lieuChoisi();
    choisirLieuPrefere(lieu.id);
    document.getElementById("adresse-lieu").textContent = lieu.adresse;
    afficherErreurValidation("");
    boutonApprouver.disabled = true;
    listeHeures.replaceChildren();
    messageHeures.textContent = "Recherche des heures de livraison…";
    document.getElementById("prix-livraison").textContent = "Calcul…";

    try {
        commande = await choisirLieu(commande.id, lieu.titre, lieu.adresse);
    } catch (cause) {
        if (numero === version) {
            messageHeures.textContent = message(cause);
        }
        return;
    }

    const [heures, devis] = await Promise.allSettled([lireHeuresLivraison(commande.id), demanderDevisLivraison(demandeLivraison())]);
    if (numero !== version) {
        return;
    }
    if (heures.status === "fulfilled") {
        afficherHeures(heures.value);
    } else {
        messageHeures.textContent = message(heures.reason);
    }
    devisLivraison = devis.status === "fulfilled" ? devis.value : null;
    if (devis.status === "rejected") {
        afficherErreurValidation(`Frais de livraison indisponibles : ${message(devis.reason)}`);
    }
    afficherPrix();
}

/* ---------- Approbation ---------- */

// le devis PS7 peut avoir expiré pendant que l'utilisateur hésitait : on en redemande un
async function creerMission() {
    try {
        return await accepterDevisLivraison(devisLivraison.id);
    } catch {
        devisLivraison = await demanderDevisLivraison(demandeLivraison());
        return accepterDevisLivraison(devisLivraison.id);
    }
}

function afficherConfirmation(commandePayee, heure, lieu, mission, erreurMission) {
    const livraison = Number(devisLivraison?.price ?? 0);
    const promotion = commandePayee.discountAmount > 0
        ? ` (promotion « ${commandePayee.appliedPromotion} » : −${formaterPrix(commandePayee.discountAmount)})`
        : "";
    document.getElementById("texte-confirme").textContent =
        `Repas ${formaterPrix(commandePayee.finalPrice)}${promotion} · livraison ${formaterPrix(livraison)} · total ${formaterPrix(commandePayee.finalPrice + livraison)}.`;
    document.getElementById("texte-livraison-confirmee").textContent =
        `Livraison prévue à ${formaterHeure(heure)} (${libelleJour(heure).toLowerCase()}), ${lieu.titre}.`;

    const avertissement = document.getElementById("avertissement-livraison");
    avertissement.hidden = Boolean(mission);
    avertissement.textContent = mission ? "" :
        `Votre commande est payée mais le service de livraison n’a pas pu créer la course : ${message(erreurMission)} Le suivi affichera l’état donné par le restaurant.`;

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
        afficherErreurValidation("Choisissez une heure de livraison.");
        return;
    }
    if (signature(lirePanier()) !== signature(panier)) {
        afficherErreurValidation("Le panier a changé. Retournez au panier avant de valider le devis.");
        return;
    }

    boutonApprouver.disabled = true;
    choixLieu.disabled = true;
    let etape = "validation";
    try {
        // après un paiement refusé la commande est déjà validée : on repasse directement au paiement
        if (!commandeValidee) {
            boutonApprouver.textContent = "Validation…";
            await choisirHeure(commande.id, heure);
            commande = await validerCommande(commande.id);
            commandeValidee = true;
        }
        etape = "paiement";
        boutonApprouver.textContent = "Paiement…";
        const paiement = await payerCommande(commande.id);
        supprimer(CLES.brouillon);

        let mission = null;
        let erreurMission = null;
        try {
            mission = await creerMission();
        } catch (cause) {
            erreurMission = cause;
        }

        const creeLe = new Date().toISOString();
        ecrire(CLES.commandeEnCours, { id: paiement.order.id, restaurantNom: paiement.order.restaurantName, creeLe });
        enregistrerMission(paiement.order.id, { jobId: mission?.id ?? null, creeLe, lieu: lieu.id });
        viderPanier();
        afficherConfirmation(paiement.order, heure, lieu, mission, erreurMission);
    } catch (cause) {
        if (cause instanceof ErreurApi && cause.statut === 402) {
            afficherErreurValidation("Le paiement a été refusé. Votre commande reste à payer : vous pouvez réessayer.");
        } else if (cause instanceof ErreurApi && cause.statut === 409 && etape === "validation") {
            afficherErreurValidation(`${cause.message}. Choisissez une autre heure.`);
            changerLieu();
        } else {
            afficherErreurValidation(message(cause));
        }
    } finally {
        choixLieu.disabled = commandeValidee;
        boutonApprouver.textContent = "Approuver le devis";
        boutonApprouver.disabled = !devisLivraison || !heureChoisie();
    }
});

listeHeures.addEventListener("change", afficherPrix);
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
        afficherErreur("Votre panier est vide. Ajoutez des plats avant de demander un devis.");
        return;
    }

    try {
        // sans session, la passerelle répond 401 et on part sur la page de connexion
        await lireCompte();
        restaurant = await lireRestaurant(panier.restaurantId);
        commande = await preparerBrouillon();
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
    document.getElementById("nom-restaurant").textContent = commande.restaurantName ?? restaurant.name;
    afficherArticles();
    afficherPrix();
    chargement.hidden = true;
    formulaire.hidden = false;
    await changerLieu();
}

preparerDevis();

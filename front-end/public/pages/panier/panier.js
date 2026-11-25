import { lireSuggestions } from "/utils/api/coo.js";
import { lireCompteSiConnecte } from "/utils/api/compte.js";
import { synchroniserBrouillon } from "/utils/brouillon.js";
import { formaterNombreArticles, formaterPrix } from "/utils/format.js";
import { PAGES } from "/utils/site.js";
import { ajouterAuPanier, EVENEMENT_PANIER, lirePanier, nombreArticles, retirerDuPanier, totalPanier } from "/utils/stockage.js";

const zoneVide = document.getElementById("panier-vide");
const contenu = document.getElementById("panier-contenu");
const listeArticles = document.getElementById("liste-articles");
const zoneRecommandations = document.getElementById("recommandations");
const message = document.getElementById("message-panier");
// chaque changement du panier redemande les suggestions ; seule la réponse du dernier panier est affichée
let version = 0;
// un seul échange à la fois avec le brouillon, sinon deux synchronisations ajouteraient deux fois le même plat
let file = Promise.resolve();

document.getElementById("lien-decouvrir").href = PAGES.accueil;
document.getElementById("lien-devis").href = PAGES.devis;

function element(balise, classe, texte) {
    const noeud = document.createElement(balise);
    if (classe) noeud.className = classe;
    if (texte !== undefined) noeud.textContent = texte;
    return noeud;
}

function creerBoutonQuantite(ligne, action, symbole, libelle) {
    const bouton = element("button", "", symbole);
    bouton.type = "button";
    bouton.setAttribute("aria-label", `${libelle} ${ligne.name}`);
    bouton.addEventListener("click", () => {
        if (action === "ajouter") {
            const panier = lirePanier();
            ajouterAuPanier({ id: panier.restaurantId, name: panier.restaurantNom },
                { id: ligne.dishId, name: ligne.name, price: ligne.unitPrice });
        } else {
            retirerDuPanier(ligne.dishId);
        }
        message.textContent = `${ligne.name} : quantité mise à jour.`;
    });
    return bouton;
}

function afficherArticles(panier) {
    listeArticles.replaceChildren();
    for (const ligne of panier.lignes) {
        const item = element("li", "panier-article");
        const details = element("div", "panier-article__details");
        details.append(element("p", "panier-article__nom", ligne.name),
            element("p", "panier-article__prix", `${formaterPrix(ligne.unitPrice)} l’unité`));

        const quantite = element("div", "panier-article__quantite");
        const valeur = element("output", "", String(ligne.quantity));
        valeur.setAttribute("aria-label", `Quantité de ${ligne.name}`);
        quantite.append(creerBoutonQuantite(ligne, "retirer", "−", "Retirer une unité de"),
            valeur, creerBoutonQuantite(ligne, "ajouter", "+", "Ajouter une unité de"));

        const actions = element("div", "panier-article__actions");
        actions.append(quantite, element("span", "panier-article__total", formaterPrix(ligne.unitPrice * ligne.quantity)));
        item.append(details, actions);
        listeArticles.append(item);
    }
}

function afficherRecommandations(panier, suggestions) {
    if (suggestions.length === 0) {
        zoneRecommandations.textContent = "Aucune suggestion pour ce panier.";
        return;
    }

    const liste = element("ul", "panier-recommandations");
    for (const plat of suggestions) {
        const item = element("li", "panier-recommandation");
        const details = element("div", "panier-recommandation__details");
        details.append(element("p", "panier-recommandation__nom", plat.name),
            element("p", "panier-recommandation__description", plat.description));
        const actions = element("div", "panier-recommandation__actions");
        const bouton = element("button", "bouton bouton--secondaire", "Ajouter");
        bouton.type = "button";
        bouton.setAttribute("aria-label", `Ajouter ${plat.name} au panier`);
        bouton.addEventListener("click", () => {
            ajouterAuPanier({ id: panier.restaurantId, name: panier.restaurantNom }, plat);
            message.textContent = `${plat.name} ajouté au panier.`;
        });
        actions.append(element("span", "panier-recommandation__prix", formaterPrix(plat.price)), bouton);
        item.append(details, actions);
        liste.append(item);
    }
    zoneRecommandations.replaceChildren(liste);
}

// suggestions AI3* du COO pour le contenu actuel du panier (brouillon tenu à jour) ; une panne n'empêche
// pas d'utiliser le panier
function chargerRecommandations() {
    const numero = ++version;
    zoneRecommandations.textContent = "Chargement des suggestions…";
    zoneRecommandations.setAttribute("aria-busy", "true");
    file = file.then(async () => {
        // un panier plus récent attend son tour : inutile de calculer celui-ci
        if (numero !== version) return;
        const panier = lirePanier();
        let texte = null;
        try {
            if (!await lireCompteSiConnecte()) {
                texte = "Connectez-vous pour voir les suggestions adaptées à votre panier.";
            } else {
                const commande = await synchroniserBrouillon(panier);
                const suggestions = await lireSuggestions(commande.id);
                if (numero === version) afficherRecommandations(panier, suggestions);
            }
        } catch {
            texte = "Les suggestions sont momentanément indisponibles. Votre panier reste utilisable.";
        }
        if (numero === version) {
            if (texte) zoneRecommandations.textContent = texte;
            zoneRecommandations.removeAttribute("aria-busy");
        }
    });
}

function afficherPanier() {
    const panier = lirePanier();
    const estVide = panier.lignes.length === 0;
    zoneVide.hidden = !estVide;
    contenu.hidden = estVide;
    if (estVide) {
        version++;
        return;
    }

    document.getElementById("nom-restaurant").textContent = panier.restaurantNom;
    document.getElementById("lien-restaurant").href = `${PAGES.restaurant}?id=${encodeURIComponent(panier.restaurantId)}`;
    const nombre = nombreArticles(panier);
    document.getElementById("nombre-articles").textContent = `(${formaterNombreArticles(nombre)})`;
    const sousTotal = formaterPrix(totalPanier(panier));
    document.getElementById("prix-articles").textContent = sousTotal;
    document.getElementById("sous-total").textContent = sousTotal;
    afficherArticles(panier);
    chargerRecommandations();
}

afficherPanier();
window.addEventListener(EVENEMENT_PANIER, afficherPanier);

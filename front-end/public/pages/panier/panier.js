import { lireCarte } from "/utils/api/coo.js";
import { ErreurApi } from "/utils/api/client.js";
import { formaterCreneau, formaterDate, formaterNombreArticles, formaterPrix } from "/utils/format.js";
import { PAGES } from "/utils/site.js";
import { ajouterAuPanier, EVENEMENT_PANIER, lirePanier, nombreArticles, retirerDuPanier, totalPanier } from "/utils/stockage.js";

const zoneVide = document.getElementById("panier-vide");
const contenu = document.getElementById("panier-contenu");
const listeArticles = document.getElementById("liste-articles");
const zoneRecommandations = document.getElementById("recommandations");
const message = document.getElementById("message-panier");
let carteChargee = null;
let restaurantCharge = null;

document.getElementById("lien-decouvrir").href = PAGES.accueil;
const lienDevis = document.getElementById("lien-devis");

function mettreAJourLienDevis() {
    const creneau = document.querySelector('input[name="creneau"]:checked').value;
    const adresse = new URL(PAGES.devis, location.origin);
    adresse.searchParams.set("creneau", creneau);
    lienDevis.href = `${adresse.pathname}${adresse.search}`;
}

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

function afficherRecommandations(panier) {
    if (!carteChargee || restaurantCharge !== panier.restaurantId) return;
    const suggestions = carteChargee.filter(plat => !panier.lignes.some(ligne => ligne.dishId === plat.id)).slice(0, 2);
    if (suggestions.length === 0) {
        zoneRecommandations.textContent = "Vous avez déjà ajouté tous les plats disponibles de ce restaurant.";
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

async function chargerRecommandations(restaurantId) {
    if (restaurantCharge === restaurantId) return;
    restaurantCharge = restaurantId;
    carteChargee = null;
    zoneRecommandations.textContent = "Chargement des suggestions…";
    zoneRecommandations.setAttribute("aria-busy", "true");
    try {
        const carte = await lireCarte(restaurantId);
        if (restaurantCharge !== restaurantId) return;
        carteChargee = carte;
        afficherRecommandations(lirePanier());
    } catch (erreur) {
        if (restaurantCharge !== restaurantId) return;
        zoneRecommandations.textContent = erreur instanceof ErreurApi
            ? erreur.message : "Les suggestions sont momentanément indisponibles.";
    } finally {
        if (restaurantCharge === restaurantId) zoneRecommandations.removeAttribute("aria-busy");
    }
}

function afficherPanier() {
    const panier = lirePanier();
    const estVide = panier.lignes.length === 0;
    zoneVide.hidden = !estVide;
    contenu.hidden = estVide;
    if (estVide) {
        restaurantCharge = null;
        carteChargee = null;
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
    if (restaurantCharge === panier.restaurantId && carteChargee) afficherRecommandations(panier);
    else chargerRecommandations(panier.restaurantId);
}

function afficherCreneaux() {
    const groupe = document.getElementById("creneaux");
    const maintenant = Date.now();
    const demiHeure = 30 * 60 * 1000;
    const premierDebut = Math.ceil((maintenant + 60 * 60 * 1000) / demiHeure) * demiHeure;
    for (let index = 0; index < 3; index++) {
        const debut = new Date(premierDebut + index * demiHeure);
        const fin = new Date(debut.getTime() + demiHeure);
        const libelle = formaterCreneau(debut, fin);
        const option = element("label", "panier-creneau");
        const saisie = element("input");
        saisie.type = "radio";
        saisie.name = "creneau";
        saisie.value = debut.toISOString();
        const texte = element("span");
        texte.append(element("strong", "", libelle), element("small", "", formaterDate(debut)));
        option.append(saisie, texte);
        groupe.append(option);
    }
}

afficherCreneaux();
document.getElementById("creneaux").addEventListener("change", mettreAJourLienDevis);
mettreAJourLienDevis();
afficherPanier();
window.addEventListener(EVENEMENT_PANIER, afficherPanier);

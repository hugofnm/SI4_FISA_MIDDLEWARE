import { ErreurApi } from "/utils/api/client.js";
import { lireCompte } from "/utils/api/compte.js";
import { listerCommandes, suivreLivraison } from "/utils/api/coo.js";
import { formaterCreneauLivraison, formaterDate, formaterHeure, formaterNombreArticles, formaterPrix } from "/utils/format.js";
import { STATUTS_LIVRAISON } from "/utils/libelles.js";
import { PAGES } from "/utils/site.js";

const ONGLETS = ["en-cours", "a-venir", "historique"];
const NOMBRE_DERNIERES_COMMANDES = 3;
// Une commande dont la livraison n'a pas commencé et qui est demandée dans plus d'une heure est « à venir ».
const DELAI_PROGRAMMEE = 60 * 60 * 1000;

// Statuts de l'API COO (OrderStatus et DeliveryStatus)
const COMMANDE_TERMINEE = ["DONE", "CANCELLED"];
const LIVRAISON_TERMINEE = ["DELIVERED", "CLOSED", "FAILED", "CANCELLED", "REJECTED"];
const LIVRAISON_PAS_COMMENCEE = [null, undefined, "REQUESTED", "ACCEPTED"];

const panneau = document.getElementById("panneau-commandes");
const onglets = [...document.querySelectorAll('[role="tab"]')];
let commandes = null;
let ongletActif = lireOngletDepuisAdresse();

/* ---------- Outils ---------- */

function element(balise, classe, texte) {
    const noeud = document.createElement(balise);
    if (classe) noeud.className = classe;
    if (texte !== undefined) noeud.textContent = texte;
    return noeud;
}

function lireOngletDepuisAdresse() {
    const onglet = new URLSearchParams(location.search).get("onglet");
    return ONGLETS.includes(onglet) ? onglet : ONGLETS[0];
}

function lienSuivi(commande) {
    return `${PAGES.suivi}?id=${encodeURIComponent(commande.orderId)}`;
}

// L'API COO n'a pas de numéro de commande lisible : on affiche le début de l'identifiant.
function reference(commande) {
    return commande.orderId.slice(0, 8).toUpperCase();
}

function nombreArticles(commande) {
    return commande.lines.reduce((total, ligne) => total + ligne.quantity, 0);
}

// Repas et livraison ; le prix du repas seul si le COO n'a pas gardé le devis de livraison.
function prixTotal(commande) {
    return commande.finalPrice + Number(commande.livraison?.deliveryPrice ?? 0);
}

// « total (articles …, livraison …) », ou le prix des articles seul quand la livraison n'est pas connue.
function libellePrix(commande) {
    const livraison = commande.livraison?.deliveryPrice;
    if (livraison == null) {
        return formaterPrix(commande.finalPrice);
    }
    return `${formaterPrix(prixTotal(commande))} (articles ${formaterPrix(commande.finalPrice)}, livraison ${formaterPrix(Number(livraison))})`;
}

function libelleJour(valeur) {
    const date = new Date(valeur);
    const debutDuJour = d => new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime();
    const ecart = Math.round((debutDuJour(date) - debutDuJour(new Date())) / (24 * 60 * 60 * 1000));
    if (ecart === 0) return "Aujourd'hui";
    if (ecart === 1) return "Demain";
    return formaterDate(date);
}

/* ---------- Classement des commandes ---------- */

function statutLivraison(commande) {
    return commande.livraison?.status ?? commande.deliveryStatus;
}

function causeEchec(commande) {
    return commande.livraison?.failureCause ?? commande.failureCause;
}

function estTerminee(commande) {
    return COMMANDE_TERMINEE.includes(commande.orderStatus) || LIVRAISON_TERMINEE.includes(statutLivraison(commande));
}

function estProgrammee(commande) {
    const heureDemandee = commande.livraison?.requestedDeliveryTime;
    return !estTerminee(commande)
        && LIVRAISON_PAS_COMMENCEE.includes(statutLivraison(commande))
        && Boolean(heureDemandee)
        && new Date(heureDemandee).getTime() - Date.now() > DELAI_PROGRAMMEE;
}

function commandesDe(onglet) {
    const parDate = (a, b) => new Date(b.orderDate) - new Date(a.orderDate);
    if (onglet === "historique") {
        return commandes.filter(estTerminee).sort(parDate);
    }
    if (onglet === "a-venir") {
        const parHeure = (a, b) => new Date(a.livraison.requestedDeliveryTime) - new Date(b.livraison.requestedDeliveryTime);
        return commandes.filter(estProgrammee).sort(parHeure);
    }
    return commandes.filter(c => !estTerminee(c) && !estProgrammee(c)).sort(parDate);
}

/* ---------- Affichage ---------- */

function creerBadge(commande) {
    const libelle = estProgrammee(commande)
        ? "Programmée"
        : STATUTS_LIVRAISON[statutLivraison(commande)] ?? "Commande enregistrée";
    const badge = element("span", "badge commande__statut");
    const point = element("span", "badge__point");
    point.setAttribute("aria-hidden", "true");
    badge.append(point, libelle);
    return badge;
}

function momentDeLivraison(commande) {
    const livraison = commande.livraison;
    if (estProgrammee(commande)) {
        return `${libelleJour(livraison.requestedDeliveryTime)}, ${formaterCreneauLivraison(livraison.requestedDeliveryTime)}`;
    }
    if (livraison?.estimatedArrivalTime) {
        return `Arrivée estimée à ${formaterHeure(livraison.estimatedArrivalTime)}`;
    }
    if (livraison?.requestedDeliveryTime) {
        return `Livraison prévue ${formaterCreneauLivraison(livraison.requestedDeliveryTime)}`;
    }
    return "Recherche d'un livreur en cours";
}

function creerCarteCommande(commande) {
    const carte = element("article", "carte commande");
    const titre = element("h2", "carte__titre", commande.restaurantName);
    const resume = element("p", "texte-discret commande__resume",
        `Commande n° ${reference(commande)} · ${formaterNombreArticles(nombreArticles(commande))} · ${libellePrix(commande)}`);

    const pied = element("div", "commande__pied");
    const libelleBouton = estProgrammee(commande) ? "Voir la commande" : "Suivre la livraison";
    const bouton = element("a", "bouton bouton--principal", libelleBouton);
    bouton.href = lienSuivi(commande);
    bouton.setAttribute("aria-label", `${libelleBouton} ${commande.restaurantName}`);
    pied.append(element("p", "commande__moment", momentDeLivraison(commande)), bouton);

    carte.append(creerBadge(commande), titre, resume, pied);
    return carte;
}

function creerListeCommandesPassees(liste, niveauTitre) {
    const ul = element("ul", "commandes-passees");
    for (const commande of liste) {
        const date = formaterDate(commande.orderDate);
        const item = element("li", "carte commande-passee");

        const gauche = element("div");
        const details = [date, formaterNombreArticles(nombreArticles(commande))];
        const statut = statutLivraison(commande);
        const cause = causeEchec(commande);
        if (cause === "CUSTOMER_FAULT") {
            details.push("Livraison échouée : client absent");
        } else if (cause === "OPERATOR_INITIATIVE") {
            details.push(commande.paymentStatus === "REFUNDED"
                ? "Livraison échouée : paiement remboursé"
                : "Livraison échouée");
        } else if (statut && statut !== "DELIVERED") {
            details.push(STATUTS_LIVRAISON[statut] ?? statut);
        } else if (commande.orderStatus === "CANCELLED") {
            details.push("Annulée");
        }
        gauche.append(element(niveauTitre, "commande-passee__restaurant", commande.restaurantName),
            element("p", "commande-passee__details", details.join(" · ")));

        const droite = element("div", "commande-passee__droite");
        const lien = element("a", "commande-passee__lien", "Voir le détail ");
        lien.href = lienSuivi(commande);
        lien.setAttribute("aria-label", `Voir le détail de la commande ${commande.restaurantName} du ${date}`);
        const fleche = element("span", "", "→");
        fleche.setAttribute("aria-hidden", "true");
        lien.append(fleche);
        droite.append(element("strong", "", libellePrix(commande)), lien);

        item.append(gauche, droite);
        ul.append(item);
    }
    return ul;
}

function creerMessageVide(texte, avecLien) {
    const bloc = element("div", "carte commandes__vide");
    bloc.append(element("p", "texte-discret", texte));
    if (avecLien) {
        const lien = element("a", "bouton bouton--secondaire", "Découvrir les restaurants");
        lien.href = PAGES.accueil;
        bloc.append(lien);
    }
    return bloc;
}

function afficherEnCours() {
    const enCours = commandesDe("en-cours");
    const contenu = enCours.length > 0
        ? enCours.map(creerCarteCommande)
        : [creerMessageVide("Aucune commande en cours pour le moment.", true)];

    const passees = commandesDe("historique").slice(0, NOMBRE_DERNIERES_COMMANDES);
    if (passees.length > 0) {
        const section = element("section", "pile commandes__section");
        const titre = element("h2", "commandes__titre-section", "Vos dernières commandes");
        titre.id = "titre-dernieres-commandes";
        section.setAttribute("aria-labelledby", titre.id);
        section.append(titre, creerListeCommandesPassees(passees, "h3"));
        contenu.push(section);
    }
    return contenu;
}

function afficherAVenir() {
    const aVenir = commandesDe("a-venir");
    const contenu = aVenir.length > 0
        ? aVenir.map(creerCarteCommande)
        : [creerMessageVide("Aucune livraison programmée.", true)];

    const encart = element("section", "carte carte--verte commandes__encart");
    encart.append(element("h2", "commandes__encart-titre", "Un déjeuner déjà organisé"),
        element("p", "commandes__encart-texte", "Retrouvez ici vos commandes programmées et modifiez le créneau avant la préparation."));
    contenu.push(encart);
    return contenu;
}

function afficherHistorique() {
    const historique = commandesDe("historique");
    return historique.length > 0
        ? [creerListeCommandesPassees(historique, "h2")]
        : [creerMessageVide("Vous n'avez pas encore de commande passée.", false)];
}

function afficherPanneau() {
    if (!commandes) return;
    const contenu = ongletActif === "a-venir" ? afficherAVenir()
        : ongletActif === "historique" ? afficherHistorique()
        : afficherEnCours();
    panneau.replaceChildren(...contenu);
}

/* ---------- Onglets ---------- */

function choisirOnglet(onglet, { focus = false } = {}) {
    ongletActif = onglet;
    for (const bouton of onglets) {
        const actif = bouton.dataset.onglet === onglet;
        bouton.setAttribute("aria-selected", String(actif));
        bouton.tabIndex = actif ? 0 : -1;
        if (actif) {
            panneau.setAttribute("aria-labelledby", bouton.id);
            if (focus) bouton.focus();
        }
    }
    const adresse = new URL(location.href);
    adresse.searchParams.set("onglet", onglet);
    history.replaceState(null, "", `${adresse.pathname}${adresse.search}`);
    afficherPanneau();
}

for (const bouton of onglets) {
    bouton.addEventListener("click", () => choisirOnglet(bouton.dataset.onglet));
    bouton.addEventListener("keydown", evenement => {
        const index = onglets.indexOf(bouton);
        const cible = { ArrowRight: index + 1, ArrowLeft: index - 1, Home: 0, End: onglets.length - 1 }[evenement.key];
        if (cible === undefined) return;
        evenement.preventDefault();
        const suivant = onglets[(cible + onglets.length) % onglets.length];
        choisirOnglet(suivant.dataset.onglet, { focus: true });
    });
}

/* ---------- Chargement ---------- */

// Le suivi donne l'heure demandée et l'arrivée estimée, et le prix de livraison : il est aussi chargé
// pour les commandes terminées, dont l'historique affiche le total livraison comprise.
async function ajouterSuivi(commande) {
    try {
        return { ...commande, livraison: await suivreLivraison(commande.orderId) };
    } catch {
        return commande;
    }
}

async function chargerCommandes() {
    panneau.setAttribute("aria-busy", "true");
    try {
        const compte = await lireCompte();
        const liste = await listerCommandes(compte.id);
        commandes = await Promise.all(liste.map(ajouterSuivi));
        afficherPanneau();
    } catch (erreur) {
        const bloc = element("div", "carte commandes__vide");
        bloc.setAttribute("role", "alert");
        bloc.append(element("p", "", erreur instanceof ErreurApi ? erreur.message : "Une erreur inattendue est survenue."));
        const reessayer = element("button", "bouton bouton--secondaire", "Réessayer");
        reessayer.type = "button";
        reessayer.addEventListener("click", () => {
            panneau.replaceChildren(element("p", "carte texte-discret", "Chargement de vos commandes…"));
            chargerCommandes();
        });
        bloc.append(reessayer);
        panneau.replaceChildren(bloc);
    } finally {
        panneau.removeAttribute("aria-busy");
    }
}

choisirOnglet(ongletActif);
chargerCommandes();

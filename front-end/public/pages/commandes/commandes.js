import { listerCommandes } from "/utils/api/ps7.js";
import { ErreurApi } from "/utils/api/client.js";
import { STATUTS_COMMANDE } from "/utils/api/donnees-exemple.js";
import { formaterCreneau, formaterDate, formaterHeure, formaterNombreArticles, formaterPrix } from "/utils/format.js";
import { PAGES } from "/utils/site.js";

const ONGLETS = ["en-cours", "a-venir", "historique"];
const STATUTS_TERMINES = ["livree", "annulee"];
const NOMBRE_DERNIERES_COMMANDES = 3;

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
    return `${PAGES.suivi}?id=${encodeURIComponent(commande.id)}`;
}

function nombreArticles(commande) {
    return commande.lignes.reduce((total, ligne) => total + ligne.quantity, 0);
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

function estTerminee(commande) {
    return STATUTS_TERMINES.includes(commande.statut);
}

function estProgrammee(commande) {
    return !estTerminee(commande)
        && commande.statut !== "en-livraison"
        && (commande.statut === "programmee" || commande.creneau?.type === "programme");
}

function commandesDe(onglet) {
    const parDate = (a, b) => new Date(b.creeLe) - new Date(a.creeLe);
    if (onglet === "historique") {
        return commandes.filter(estTerminee).sort(parDate);
    }
    if (onglet === "a-venir") {
        return commandes.filter(estProgrammee).sort((a, b) => new Date(a.creneau.debut) - new Date(b.creneau.debut));
    }
    return commandes.filter(c => !estTerminee(c) && !estProgrammee(c)).sort(parDate);
}

/* ---------- Affichage ---------- */

function creerBadge(commande) {
    const badge = element("span", `badge commande__statut${commande.statut === "annulee" ? " badge--neutre" : ""}`);
    const point = element("span", "badge__point");
    point.setAttribute("aria-hidden", "true");
    badge.append(point, STATUTS_COMMANDE[commande.statut] ?? commande.statut);
    return badge;
}

function momentDeLivraison(commande) {
    if (estProgrammee(commande) && commande.creneau?.debut) {
        return `${libelleJour(commande.creneau.debut)}, ${formaterCreneau(commande.creneau.debut, commande.creneau.fin)}`;
    }
    if (commande.arriveeEstimee) {
        return `Arrivée estimée à ${formaterHeure(commande.arriveeEstimee)}`;
    }
    return "Recherche d'un livreur en cours";
}

function creerCarteCommande(commande) {
    const carte = element("article", "carte commande");
    const titre = element("h2", "carte__titre", commande.restaurantNom);
    const resume = element("p", "texte-discret commande__resume",
        `Commande n° ${commande.numero ?? commande.id} · ${formaterNombreArticles(nombreArticles(commande))} · ${formaterPrix(commande.total)}`);

    const pied = element("div", "commande__pied");
    const libelleBouton = estProgrammee(commande) ? "Voir la commande" : "Suivre la livraison";
    const bouton = element("a", "bouton bouton--principal", libelleBouton);
    bouton.href = lienSuivi(commande);
    bouton.setAttribute("aria-label", `${libelleBouton} ${commande.restaurantNom}`);
    pied.append(element("p", "commande__moment", momentDeLivraison(commande)), bouton);

    carte.append(creerBadge(commande), titre, resume, pied);
    return carte;
}

function creerListeCommandesPassees(liste, niveauTitre) {
    const ul = element("ul", "commandes-passees");
    for (const commande of liste) {
        const date = formaterDate(commande.creeLe);
        const item = element("li", "carte commande-passee");

        const gauche = element("div");
        const details = [date, formaterNombreArticles(nombreArticles(commande))];
        if (commande.statut === "annulee") details.push("Annulée");
        gauche.append(element(niveauTitre, "commande-passee__restaurant", commande.restaurantNom),
            element("p", "commande-passee__details", details.join(" · ")));

        const droite = element("div", "commande-passee__droite");
        const lien = element("a", "commande-passee__lien", "Voir le détail ");
        lien.href = lienSuivi(commande);
        lien.setAttribute("aria-label", `Voir le détail de la commande ${commande.restaurantNom} du ${date}`);
        const fleche = element("span", "", "→");
        fleche.setAttribute("aria-hidden", "true");
        lien.append(fleche);
        droite.append(element("strong", "", formaterPrix(commande.total)), lien);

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

async function chargerCommandes() {
    panneau.setAttribute("aria-busy", "true");
    try {
        commandes = await listerCommandes();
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

import { ouvrirModale } from "/components/modale/modale.js";
import { lireSuiviCommande } from "/utils/api/ps7.js";
import { ErreurApi, MODE_EXEMPLE } from "/utils/api/client.js";
import { formaterCreneau, formaterHeure } from "/utils/format.js";
import { PAGES } from "/utils/site.js";
import { CLES, lire } from "/utils/stockage.js";

const commande = lire(CLES.commandeEnCours);
const parametreEtat = new URLSearchParams(location.search).get("etat");
const etatForce = MODE_EXEMPLE && ["recherche", "accepte"].includes(parametreEtat) ? parametreEtat : null;
const elements = {
    chargement: document.getElementById("message-chargement"),
    erreur: document.getElementById("message-erreur"),
    texteErreur: document.getElementById("texte-erreur"),
    contenu: document.getElementById("contenu-suivi"),
    titre: document.getElementById("titre-suivi"),
    description: document.getElementById("description-suivi"),
    numero: document.getElementById("numero-commande"),
    badge: document.getElementById("badge-statut"),
    titreStatut: document.getElementById("titre-statut"),
    texteStatut: document.getElementById("texte-statut"),
    etapes: document.getElementById("etapes-suivi"),
    livreur: document.getElementById("nom-livreur"),
    attente: document.getElementById("information-attente"),
    attenteCarte: document.getElementById("attente-livreur"),
    annuler: document.getElementById("bouton-annuler"),
    notification: document.getElementById("notification-suivi"),
    noteSimulation: document.getElementById("note-simulation"),
    etiquetteCarte: document.getElementById("etiquette-carte"),
    carteSecours: document.getElementById("carte-secours"),
    carte: document.getElementById("carte-suivi"),
    modale: document.getElementById("modale-annulation"),
    texteAnnulation: document.getElementById("texte-annulation"),
    recapitulatif: document.getElementById("recapitulatif-annulation")
};

let carte = null;
let calques = null;
let missionCourante = null;
let statutPrecedent = null;
let actualisationEnCours = false;
let carteCadree = false;
let erreurActualisation = false;

document.getElementById("lien-retour").href = PAGES.accueil;

function heureOuTexte(valeur) {
    const date = new Date(valeur);
    return Number.isNaN(date.getTime()) ? "À venir" : formaterHeure(date);
}

function heureCreneau(mission) {
    if (mission.creneau?.debut && mission.creneau?.fin) {
        return formaterCreneau(mission.creneau.debut, mission.creneau.fin);
    }
    if (mission.deadline) {
        const fin = new Date(mission.deadline);
        if (!Number.isNaN(fin.getTime())) {
            return formaterCreneau(new Date(fin.getTime() - 30 * 60_000), fin);
        }
    }
    return "à confirmer";
}

function estPositionValide(position) {
    return position && Number.isFinite(Number(position.latitude)) && Number.isFinite(Number(position.longitude))
        && Math.abs(Number(position.latitude)) <= 90 && Math.abs(Number(position.longitude)) <= 180;
}

function coordonnees(position) {
    return [Number(position.latitude), Number(position.longitude)];
}

function creerRepere(position, nom, classe) {
    const icone = window.L.divIcon({
        className: "",
        html: `<span class="suivi__repere ${classe}" aria-hidden="true"></span>`,
        iconSize: [24, 24],
        iconAnchor: [12, 12]
    });
    const repere = window.L.marker(coordonnees(position), { icon: icone, title: nom, alt: nom });
    const libelle = document.createElement("span");
    libelle.textContent = nom;
    repere.bindTooltip(libelle, { permanent: true, direction: "top", offset: [0, -12], className: "suivi__infobulle" });
    return repere;
}

function afficherCarte(mission) {
    if (!window.L) {
        elements.carteSecours.hidden = false;
        return;
    }
    if (!carte) {
        carte = window.L.map(elements.carte, { scrollWheelZoom: false });
        const tuiles = window.L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
            maxZoom: 19,
            attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors'
        });
        tuiles.addTo(carte);
        tuiles.on("tileerror", () => { elements.carteSecours.hidden = false; });
        calques = window.L.layerGroup().addTo(carte);
    }

    calques.clearLayers();
    const points = [];
    if (estPositionValide(mission.pickup)) {
        creerRepere(mission.pickup, mission.restaurantNom, "").addTo(calques);
        points.push(coordonnees(mission.pickup));
    }
    if (estPositionValide(mission.dropoff)) {
        creerRepere(mission.dropoff, "Adresse de livraison", "suivi__repere--destination").addTo(calques);
        points.push(coordonnees(mission.dropoff));
    }
    if (estPositionValide(mission.livreur?.position)) {
        creerRepere(mission.livreur.position, `Livreur ${mission.livreur.nom}`, "suivi__repere--livreur").addTo(calques);
        points.push(coordonnees(mission.livreur.position));
    }
    if (mission.simulation && Array.isArray(mission.trace) && mission.trace.length > 1) {
        const vert = getComputedStyle(document.documentElement).getPropertyValue("--couleur-vert").trim();
        window.L.polyline(mission.trace, { color: vert, weight: 5 }).addTo(calques);
    }
    if (points.length === 0) {
        elements.carteSecours.hidden = false;
    } else if (!carteCadree || statutPrecedent !== mission.statut) {
        if (points.length > 1) {
            carte.fitBounds(points, { padding: [36, 36], maxZoom: 15 });
        } else {
            carte.setView(points[0], 14);
        }
        carteCadree = true;
    }
    carte.invalidateSize();
}

function ajouterEtape(libelle, statut, heure) {
    const item = document.createElement("li");
    item.className = `suivi__etape suivi__etape--${statut}`;
    const marque = document.createElement("span");
    marque.className = "suivi__etape-marque";
    marque.setAttribute("aria-hidden", "true");
    marque.textContent = statut === "terminee" ? "✓" : "";
    const texte = document.createElement("span");
    texte.className = "suivi__etape-texte";
    texte.textContent = libelle;
    const date = document.createElement("span");
    date.className = "suivi__etape-heure";
    date.textContent = heure;
    item.append(marque, texte, date);
    elements.etapes.append(item);
}

function afficherEtapes(mission) {
    elements.etapes.replaceChildren();
    if (mission.statut === "CANCELLED") {
        ajouterEtape("Commande annulée", "terminee", "");
        return;
    }
    const ordre = { PENDING: 1, ACCEPTED: 2, PICKED_UP: 2, DELIVERED: 3, CANCELLED: 0 };
    const progression = ordre[mission.statut] ?? 0;
    const depart = new Date(mission.creeLe);
    const preparation = new Date(depart.getTime() + 6 * 60_000);
    const heurePreparation = mission.simulation && !Number.isNaN(preparation.getTime())
        ? preparation.getTime() <= Date.now() ? heureOuTexte(preparation) : "En cours" : "";
    const heureAcceptation = mission.simulation && progression >= 2 && !Number.isNaN(depart.getTime())
        ? heureOuTexte(new Date(Math.min(Date.now(), depart.getTime() + 15_000))) : "";
    ajouterEtape("Commande confirmée", "terminee", heureOuTexte(mission.creeLe));
    ajouterEtape(mission.simulation ? `${mission.restaurantNom} prépare votre repas` : "Préparation du repas",
        progression > 1 ? "terminee" : "active", heurePreparation);
    ajouterEtape(progression >= 2 ? `${mission.livreur?.nom || "Un livreur"} a pris en charge la livraison` : "Recherche d’un livreur",
        progression > 2 ? "terminee" : progression === 2 ? "active" : "a-venir",
        progression >= 2 ? heureAcceptation : "En cours");
    ajouterEtape("Livraison à votre porte", progression === 3 ? "terminee" : "a-venir", heureOuTexte(mission.deadline));
}

function afficherMission(mission) {
    missionCourante = mission;
    const enAttente = mission.statut === "PENDING";
    const livree = mission.statut === "DELIVERED";
    const annulee = mission.statut === "CANCELLED";
    elements.numero.textContent = `Commande n° ${mission.numero}`;
    elements.titre.textContent = annulee ? "Livraison annulée" : enAttente ? "Commande confirmée"
        : livree ? "Votre repas est arrivé" : "Votre repas arrive";
    elements.description.textContent = enAttente
        ? mission.simulation ? `${mission.restaurantNom} prépare vos plats. Nous cherchons un livreur.`
            : "Nous cherchons un livreur pour votre commande."
        : annulee ? "Cette livraison a été annulée."
            : livree ? "Votre livraison est terminée."
            : `Suivi ${mission.simulation ? "simulé" : "actualisé"} · livraison estimée à ${heureOuTexte(mission.deadline)}`;
    elements.badge.textContent = annulee ? "Livraison annulée" : enAttente ? "✓ Devis approuvé"
        : livree ? "✓ Livraison effectuée" : "✓ Un livreur a accepté";
    elements.titreStatut.textContent = annulee ? "Commande annulée" : enAttente
        ? mission.simulation ? "Préparation en cours" : "Recherche d’un livreur"
        : livree ? "Commande livrée" : `Arrivée estimée à ${heureOuTexte(mission.deadline)}`;
    elements.texteStatut.textContent = annulee ? "Le suivi de cette commande est terminé."
        : enAttente ? `Livraison prévue entre ${heureCreneau(mission)}`
        : livree ? "Merci pour votre commande."
            : mission.statut === "PICKED_UP" ? `${mission.livreur?.nom || "Votre livreur"} est en route vers vous`
                : `${mission.livreur?.nom || "Un livreur"} a accepté votre livraison`;
    elements.livreur.textContent = mission.livreur ? `Votre livreur · ${mission.livreur.nom}` : "";
    elements.livreur.hidden = !mission.livreur;
    elements.attente.hidden = !enAttente;
    elements.attenteCarte.hidden = !enAttente;
    elements.annuler.hidden = enAttente || livree || annulee;
    elements.etiquetteCarte.textContent = enAttente ? mission.simulation ? "Carte de démonstration" : "Carte de la livraison"
        : mission.simulation ? "● Position simulée" : "● Position du livreur";
    elements.noteSimulation.hidden = !mission.simulation;
    afficherEtapes(mission);
    elements.chargement.hidden = true;
    elements.erreur.hidden = true;
    elements.contenu.hidden = false;
    afficherCarte(mission);
    if (erreurActualisation) {
        elements.notification.textContent = "";
        erreurActualisation = false;
    }
    if (statutPrecedent === "PENDING" && mission.statut === "ACCEPTED") {
        elements.notification.textContent = `Un livreur a accepté votre livraison : ${mission.livreur?.nom || "suivi disponible"}.`;
    }
    statutPrecedent = mission.statut;
}

async function actualiser() {
    if (actualisationEnCours || document.hidden) return;
    actualisationEnCours = true;
    try {
        const mission = await lireSuiviCommande(commande, { etatForce });
        afficherMission(mission);
    } catch (cause) {
        const message = cause instanceof ErreurApi ? cause.message : "Une erreur inattendue est survenue.";
        if (missionCourante) {
            elements.notification.textContent = `Impossible d’actualiser le suivi. ${message}`;
            erreurActualisation = true;
        } else {
            elements.chargement.hidden = true;
            elements.texteErreur.textContent = message;
            elements.erreur.hidden = false;
        }
    } finally {
        actualisationEnCours = false;
    }
}

elements.annuler.addEventListener("click", async () => {
    if (!missionCourante) return;
    elements.texteAnnulation.textContent = missionCourante.livreur
        ? `La livraison est déjà prise en charge par ${missionCourante.livreur.nom}. Des frais peuvent s’appliquer selon l’état de préparation.`
        : "Des frais peuvent s’appliquer selon l’état de préparation.";
    elements.recapitulatif.textContent = `Commande n° ${missionCourante.numero} · ${missionCourante.restaurantNom}`;
    const choix = await ouvrirModale(elements.modale);
    if (choix === "annuler") {
        elements.notification.textContent = "L’annulation en ligne n’est pas encore disponible. Votre livraison reste active.";
    }
});

actualiser();
const minuterie = window.setInterval(actualiser, 5_000);
document.addEventListener("visibilitychange", () => {
    if (!document.hidden) actualiser();
});
window.addEventListener("pagehide", () => window.clearInterval(minuterie), { once: true });

import { ouvrirModale } from "/components/modale/modale.js";
import { ErreurApi } from "/utils/api/client.js";
import { annulerCommande, lireCommande, lireRestaurant, suivreLivraison } from "/utils/api/coo.js";
import { annulerMission, lireLivreur, lireMission, lireSuiviLivraison, lireTrajetLivraison } from "/utils/api/ps7.js";
import { formaterHeure } from "/utils/format.js";
import { lieuParTitre, positionLivraison, positionRetrait } from "/utils/lieux.js";
import { PAGES } from "/utils/site.js";
import { CLES, lire, lireMissionLocale } from "/utils/stockage.js";

const orderId = new URLSearchParams(location.search).get("id") ?? lire(CLES.commandeEnCours)?.id ?? null;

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
    etiquetteCarte: document.getElementById("etiquette-carte"),
    carteSecours: document.getElementById("carte-secours"),
    carte: document.getElementById("carte-suivi"),
    modale: document.getElementById("modale-annulation"),
    texteAnnulation: document.getElementById("texte-annulation"),
    recapitulatif: document.getElementById("recapitulatif-annulation")
};

// statuts COO -> statuts PS7
const DEPUIS_COO = {
    REQUESTED: "PENDING",
    ACCEPTED: "PENDING",
    ASSIGNED: "ACCEPTED",
    AT_PICKUP: "ACCEPTED",
    PICKED_UP: "PICKED_UP",
    IN_TRANSIT: "PICKED_UP",
    ARRIVED: "PICKED_UP",
    DELIVERED: "DELIVERED",
    CLOSED: "DELIVERED",
    REJECTED: "CANCELLED",
    FAILED: "CANCELLED",
    CANCELLED: "CANCELLED"
};

let carte = null;
let calques = null;
let restaurant = null;
let missionCourante = null;
let statutPrecedent = null;
let actualisationEnCours = false;
let carteCadree = false;
let erreurActualisation = false;
// tracé restaurant -> client, demandé une seule fois
let traceLivraison = [];
let traceDemande = false;

// même délai que le COO (DeliveryService.CANCELLATION_WINDOW), c'est lui qui tranche
const DELAI_ANNULATION = 5_000;

function encoreAnnulable(mission) {
    const payeeLe = new Date(mission.creeLe).getTime();
    return ["PENDING", "ACCEPTED"].includes(mission.statut)
        && Number.isFinite(payeeLe) && Date.now() - payeeLe < DELAI_ANNULATION;
}

document.getElementById("lien-retour").href = PAGES.commandes;

/* ---------- Lecture des données ---------- */

function statutDepuisCoo(commande, livraison) {
    if (commande.status === "CANCELLED") return "CANCELLED";
    if (commande.status === "DONE") return "DELIVERED";
    return DEPUIS_COO[livraison?.status] ?? "PENDING";
}

async function lireSuivi() {
    const [commande, livraison] = await Promise.all([
        lireCommande(orderId),
        suivreLivraison(orderId).catch(cause => {
            if (cause instanceof ErreurApi && cause.statut === 404) return null;
            throw cause;
        })
    ]);
    if (!["REGISTERED", "DONE", "CANCELLED"].includes(commande.status)) {
        throw new ErreurApi("Cette commande n’est pas encore payée : terminez le devis pour suivre sa livraison.", 409);
    }
    restaurant ??= await lireRestaurant(commande.restaurantId).catch(() => null);

    const locale = lireMissionLocale(orderId);
    const lieu = lieuParTitre(commande.deliveryLocation?.title);
    const mission = {
        numero: orderId.slice(0, 8).toUpperCase(),
        restaurantNom: commande.restaurantName,
        lieu: commande.deliveryLocation?.title ?? "votre lieu de livraison",
        statut: statutDepuisCoo(commande, livraison),
        creeLe: locale?.creeLe ?? null,
        heurePrevue: livraison?.estimatedArrivalTime ?? livraison?.requestedDeliveryTime ?? commande.requestedDeliveryTime,
        pickup: positionRetrait(restaurant ?? { name: commande.restaurantName }),
        dropoff: lieu ? positionLivraison(lieu) : null,
        livreur: null,
        ps7: false
    };

    if (locale?.jobId) {
        if (!traceDemande) {
            traceDemande = true;
            lireTrajetLivraison(locale.jobId)
                .then(trajet => {
                    traceLivraison = (trajet.path ?? []).filter(estPositionValide).map(coordonnees);
                    // on recadre la carte sur le tracé à la prochaine actualisation
                    carteCadree = false;
                })
                .catch(() => { traceDemande = false; });
        }
        const job = await lireMission(locale.jobId);
        mission.ps7 = true;
        mission.statut = job.status;
        mission.pickup = job.request?.pickup ?? mission.pickup;
        mission.dropoff = job.request?.dropoff ?? mission.dropoff;
        if (job.followId && job.driverId && job.status !== "PENDING") {
            const [suivi, livreur] = await Promise.all([lireSuiviLivraison(job.followId), lireLivreur(job.driverId)]);
            mission.statut = suivi.status;
            mission.livreur = { id: job.driverId, nom: livreur.name, position: suivi.position };
        }
    }
    // PS7 n'a pas d'échec, c'est le COO qui le sait
    if (livraison?.status === "FAILED") {
        mission.statut = "FAILED";
    }
    return mission;
}

/* ---------- Carte ---------- */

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
    if (traceLivraison.length >= 2) {
        const vert = getComputedStyle(document.documentElement).getPropertyValue("--couleur-vert").trim() || "green";
        window.L.polyline(traceLivraison, { color: vert, weight: 4, opacity: 0.85 }).addTo(calques);
        points.push(...traceLivraison);
    }
    if (estPositionValide(mission.pickup)) {
        creerRepere(mission.pickup, mission.restaurantNom, "").addTo(calques);
        points.push(coordonnees(mission.pickup));
    }
    if (estPositionValide(mission.dropoff)) {
        creerRepere(mission.dropoff, mission.lieu, "suivi__repere--destination").addTo(calques);
        points.push(coordonnees(mission.dropoff));
    }
    // le livreur n'apparaît qu'une fois le repas récupéré : le client n'a pas à suivre son trajet jusqu'au restaurant
    if (mission.statut === "PICKED_UP" && estPositionValide(mission.livreur?.position)) {
        creerRepere(mission.livreur.position, `Livreur ${mission.livreur.nom}`, "suivi__repere--livreur").addTo(calques);
        points.push(coordonnees(mission.livreur.position));
    }
    if (points.length === 0) {
        elements.carteSecours.hidden = false;
    } else if (!carteCadree || statutPrecedent !== mission.statut) {
        if (points.length > 1) {
            carte.fitBounds(points, { padding: [36, 36], maxZoom: 16 });
        } else {
            carte.setView(points[0], 15);
        }
        carteCadree = true;
    }
    carte.invalidateSize();
}

/* ---------- Statut et étapes ---------- */

function heureOuTexte(valeur, texte = "À venir") {
    if (!valeur) return texte;
    const date = new Date(valeur);
    return Number.isNaN(date.getTime()) ? texte : formaterHeure(date);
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
    if (mission.statut === "CANCELLED" || mission.statut === "FAILED") {
        ajouterEtape(mission.statut === "FAILED" ? "Livraison échouée" : "Livraison annulée", "terminee", "");
        return;
    }
    const progression = { PENDING: 1, ACCEPTED: 2, PICKED_UP: 3, DELIVERED: 4 }[mission.statut] ?? 1;
    ajouterEtape("Commande payée", "terminee", heureOuTexte(mission.creeLe, ""));
    ajouterEtape(progression >= 2 ? `${mission.livreur?.nom || "Un livreur"} a accepté la livraison` : "Recherche d’un livreur",
        progression >= 2 ? "terminee" : "active", progression >= 2 ? "" : "En cours");
    ajouterEtape("Repas récupéré au restaurant", progression >= 3 ? "terminee" : progression === 2 ? "active" : "a-venir", "");
    ajouterEtape(`Livraison · ${mission.lieu}`, progression === 4 ? "terminee" : progression === 3 ? "active" : "a-venir",
        heureOuTexte(mission.heurePrevue));
}

function afficherMission(mission) {
    missionCourante = mission;
    const enAttente = mission.statut === "PENDING";
    const livree = mission.statut === "DELIVERED";
    const echec = mission.statut === "FAILED";
    const annulee = mission.statut === "CANCELLED" || echec;
    const heure = heureOuTexte(mission.heurePrevue, "l’heure choisie");

    elements.numero.textContent = `Commande n° ${mission.numero} · ${mission.restaurantNom}`;
    elements.titre.textContent = echec ? "La livraison n’a pas pu aboutir" : annulee ? "Livraison annulée" : enAttente ? "Commande confirmée"
        : livree ? "Votre repas est arrivé" : "Votre repas arrive";
    elements.description.textContent = echec ? "Le livreur a signalé un problème. Le campus est prévenu."
        : annulee ? "Cette livraison a été annulée."
        : livree ? "Votre livraison est terminée."
        : `Livraison prévue à ${heure} · ${mission.lieu}`;
    elements.badge.textContent = echec ? "Livraison échouée" : annulee ? "Livraison annulée" : enAttente ? "✓ Commande payée"
        : livree ? "✓ Livraison effectuée" : "✓ Un livreur a accepté";
    elements.titreStatut.textContent = echec ? "Problème de livraison" : annulee ? "Commande annulée" : enAttente ? "Recherche d’un livreur"
        : livree ? "Commande livrée" : `Livraison prévue à ${heure}`;
    elements.texteStatut.textContent = annulee ? "Le suivi de cette commande est terminé."
        : enAttente ? `Le restaurant prépare votre repas pour ${heure}.`
        : livree ? "Merci pour votre commande."
            : mission.statut === "PICKED_UP" ? `${mission.livreur?.nom || "Votre livreur"} est en route vers ${mission.lieu}.`
                : `${mission.livreur?.nom || "Un livreur"} va récupérer votre repas au restaurant.`;
    elements.livreur.textContent = mission.livreur ? `Votre livreur · ${mission.livreur.nom}` : "";
    elements.livreur.hidden = !mission.livreur;
    elements.attente.hidden = !enAttente;
    elements.attenteCarte.hidden = !enAttente;
    elements.annuler.hidden = !encoreAnnulable(mission);
    elements.etiquetteCarte.textContent = mission.livreur && mission.statut === "PICKED_UP" ? "● Position du livreur" : "Carte de la livraison";
    afficherEtapes(mission);
    elements.chargement.hidden = true;
    elements.erreur.hidden = true;
    elements.contenu.hidden = false;
    afficherCarte(mission);
    if (erreurActualisation) {
        elements.notification.textContent = "";
        erreurActualisation = false;
    }
    if (statutPrecedent === "PENDING" && mission.statut !== "PENDING" && !annulee) {
        elements.notification.textContent = `Un livreur a accepté votre livraison : ${mission.livreur?.nom || "suivi disponible"}.`;
    }
    statutPrecedent = mission.statut;
}

function afficherErreur(texte) {
    elements.chargement.hidden = true;
    elements.texteErreur.textContent = texte;
    elements.erreur.hidden = false;
}

async function actualiser() {
    if (actualisationEnCours || document.hidden) return;
    actualisationEnCours = true;
    try {
        afficherMission(await lireSuivi());
    } catch (cause) {
        const message = cause instanceof ErreurApi ? cause.message : "Une erreur inattendue est survenue.";
        if (missionCourante) {
            elements.notification.textContent = `Impossible d’actualiser le suivi. ${message}`;
            erreurActualisation = true;
        } else if (!(cause instanceof ErreurApi && cause.statut === 401)) {
            afficherErreur(message);
        }
    } finally {
        actualisationEnCours = false;
    }
}

elements.annuler.addEventListener("click", async () => {
    if (!missionCourante) return;
    elements.texteAnnulation.textContent = "Vous pouvez encore changer d’avis : la commande n’est pas encore partie en cuisine.";
    elements.recapitulatif.textContent = `Commande n° ${missionCourante.numero} · ${missionCourante.restaurantNom}`;
    const choix = await ouvrirModale(elements.modale);
    if (choix !== "annuler") return;

    elements.annuler.disabled = true;
    try {
        // d'abord la commande : le COO refuse si les 5 s sont passées, la mission suit
        await annulerCommande(orderId);
        const jobId = lireMissionLocale(orderId)?.jobId;
        if (jobId) {
            await annulerMission(jobId);
        }
        elements.notification.textContent = "Commande annulée, votre paiement est remboursé.";
        await actualiser();
    } catch (cause) {
        elements.notification.textContent = cause instanceof ErreurApi
            ? `Annulation impossible : ${cause.message}`
            : "Annulation impossible, réessayez.";
    } finally {
        elements.annuler.disabled = false;
    }
});

if (!orderId) {
    afficherErreur("Aucune commande à suivre. Retrouvez vos commandes dans l’onglet Commandes.");
} else {
    actualiser();
    // 1 s pour que la démo suive le livreur en direct
    const minuterie = window.setInterval(actualiser, 1_000);
    document.addEventListener("visibilitychange", () => {
        if (!document.hidden) actualiser();
    });
    window.addEventListener("pagehide", () => window.clearInterval(minuterie), { once: true });
}

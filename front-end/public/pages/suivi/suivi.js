import { ouvrirModale } from "/components/modale/modale.js";
import { ErreurApi } from "/utils/api/client.js";
import { annulerCommande, lireCommande, suivreLivraison } from "/utils/api/coo.js";
import { lireTrajetLivraison } from "/utils/api/ps7.js";
import { formaterCreneauLivraison, formaterHeure } from "/utils/format.js";
import { lieuParTitre, positionLivraison } from "/utils/lieux.js";
import { PAGES } from "/utils/site.js";
import { CLES, lire } from "/utils/stockage.js";
import { ecouterSuivi } from "/utils/suivi-stomp.js";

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

// statuts de livraison du COO -> étapes affichées (CREATION : PS7 n'a pas encore confirmé la mission)
const ETAPES = {
    REQUESTED: "CREATION",
    ACCEPTED: "PENDING",
    ASSIGNED: "ACCEPTED",
    AT_PICKUP: "ACCEPTED",
    PICKED_UP: "PICKED_UP",
    IN_TRANSIT: "PICKED_UP",
    ARRIVED: "PICKED_UP",
    DELIVERED: "DELIVERED",
    FAILED: "FAILED",
    CLOSED: "FAILED",
    REJECTED: "CANCELLED",
    CANCELLED: "CANCELLED"
};

let carte = null;
let calques = null;
let repereLivreur = null;
let missionCourante = null;
let statutPrecedent = null;
let actualisationEnCours = false;
let carteCadree = false;
let erreurActualisation = false;
// tracé restaurant -> client, demandé une seule fois
let traceLivraison = [];
let traceDemande = false;
let followIdEcoute = null;
let arreterEcoute = null;
let attenteMission = null;
let attenteEvenement = null;
let attenteSecours = null;

// même délai que le COO (DeliveryService.CANCELLATION_WINDOW), c'est lui qui tranche
const DELAI_ANNULATION = 5_000;

function encoreAnnulable(mission) {
    const payeeLe = new Date(mission.creeLe).getTime();
    return ["CREATION", "PENDING", "ACCEPTED"].includes(mission.statut) && !mission.annulationDemandee
        && Number.isFinite(payeeLe) && Date.now() - payeeLe < DELAI_ANNULATION;
}

document.getElementById("lien-retour").href = PAGES.commandes;

/* ---------- Lecture des données ---------- */

function statutAffiche(commande, livraison) {
    if (livraison?.failureCause) return "FAILED";
    if (commande.status === "CANCELLED") return "CANCELLED";
    if (commande.status === "DONE") return "DELIVERED";
    return ETAPES[livraison?.status] ?? "CREATION";
}

// COO fournit l'état initial et les changements d'étape ; les positions suivantes arrivent par ActiveMQ.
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

    const lieu = lieuParTitre(commande.deliveryLocation?.title);
    // heure de paiement gardée par ce navigateur, seulement pour proposer l'annulation dans les 5 s
    const payeeIci = lire(CLES.commandeEnCours);
    const jobId = livraison?.deliveryReference ?? null;
    if (jobId && !traceDemande) {
        traceDemande = true;
        lireTrajetLivraison(jobId)
            .then(trajet => {
                traceLivraison = (trajet.path ?? []).filter(estPositionValide).map(coordonnees);
                carteCadree = false;
                if (missionCourante) afficherCarte(missionCourante);
            })
            .catch(() => { traceDemande = false; });
    }
    return {
        numero: orderId.slice(0, 8).toUpperCase(),
        restaurantNom: commande.restaurantName,
        lieu: commande.deliveryLocation?.title ?? "votre lieu de livraison",
        statut: statutAffiche(commande, livraison),
        causeEchec: livraison?.failureCause ?? null,
        statutCommande: commande.status,
        statutPaiement: commande.paymentStatus,
        annulationDemandee: livraison?.cancellationRequested ?? false,
        creeLe: payeeIci?.id === orderId ? payeeIci.creeLe : null,
        heurePrevue: livraison?.estimatedArrivalTime ?? livraison?.requestedDeliveryTime ?? commande.requestedDeliveryTime,
        // heure choisie à la commande : PS7 peut la repousser quand le livreur accepte avec une tournée chargée
        heureDemandee: livraison?.requestedDeliveryTime ?? commande.requestedDeliveryTime,
        pickup: livraison?.pickup ?? null,
        dropoff: livraison?.dropoff ?? (lieu ? positionLivraison(lieu) : null),
        followId: livraison?.followId ?? null,
        livreur: livraison?.driverName ? { nom: livraison.driverName, position: livraison.driverPosition } : null
    };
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
    repereLivreur = null;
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
        repereLivreur = creerRepere(mission.livreur.position, `Livreur ${mission.livreur.nom}`, "suivi__repere--livreur").addTo(calques);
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
    marque.textContent = statut === "terminee" ? "✓" : statut === "echouee" ? "✕" : "";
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
        ajouterEtape(mission.statut === "FAILED" ? "Livraison échouée" : "Livraison annulée",
            mission.statut === "FAILED" ? "echouee" : "terminee", "");
        return;
    }
    const progression = { CREATION: 1, PENDING: 1, ACCEPTED: 2, PICKED_UP: 3, DELIVERED: 4 }[mission.statut] ?? 1;
    ajouterEtape("Commande payée", "terminee", heureOuTexte(mission.creeLe, ""));
    ajouterEtape(progression >= 2 ? `${mission.livreur?.nom || "Un livreur"} a accepté la livraison`
        : mission.statut === "CREATION" ? "Création de la livraison" : "Recherche d’un livreur",
        progression >= 2 ? "terminee" : "active", progression >= 2 ? "" : "En cours");
    ajouterEtape("Repas récupéré au restaurant", progression >= 3 ? "terminee" : progression === 2 ? "active" : "a-venir", "");
    ajouterEtape(`Livraison · ${mission.lieu}`, progression === 4 ? "terminee" : progression === 3 ? "active" : "a-venir",
        heureOuTexte(mission.heurePrevue));
}

function issueEchec(mission) {
    if (mission.causeEchec === "CUSTOMER_FAULT") {
        return {
            description: "Le livreur a signalé que vous étiez absent au lieu de livraison.",
            consequence: mission.statutPaiement === "SUCCESSFUL"
                ? "La livraison est terminée. Votre commande reste payée."
                : "La livraison est terminée. L’état du paiement n’est pas confirmé."
        };
    }
    if (mission.causeEchec === "OPERATOR_INITIATIVE") {
        return {
            description: "Le livreur a signalé un problème empêchant la livraison.",
            consequence: mission.statutPaiement === "REFUNDED"
                ? "Votre commande a été annulée et votre paiement est remboursé."
                : mission.statutCommande === "CANCELLED"
                    ? "Votre commande a été annulée. Le remboursement n’est pas confirmé."
                    : "L’échec est enregistré. L’annulation et le remboursement ne sont pas encore confirmés."
        };
    }
    return {
        description: "Le livreur a signalé un problème empêchant la livraison.",
        consequence: "Le suivi de cette livraison est terminé."
    };
}

function afficherMission(mission) {
    missionCourante = mission;
    const creation = mission.statut === "CREATION";
    const enAttente = creation || mission.statut === "PENDING";
    const livree = mission.statut === "DELIVERED";
    const echec = mission.statut === "FAILED";
    const annulee = mission.statut === "CANCELLED" || echec;
    const incident = echec ? issueEchec(mission) : null;
    const heure = heureOuTexte(mission.heurePrevue, "l’heure choisie");
    const decalee = new Date(mission.heurePrevue) - new Date(mission.heureDemandee) >= 60_000;

    elements.numero.textContent = `Commande n° ${mission.numero} · ${mission.restaurantNom}`;
    elements.titre.textContent = echec ? "La livraison n’a pas pu aboutir" : annulee ? "Livraison annulée" : enAttente ? "Commande confirmée"
        : livree ? "Votre repas est arrivé" : "Votre repas arrive";
    elements.description.textContent = echec ? incident.description
        : annulee ? "Cette livraison a été annulée."
        : livree ? "Votre livraison est terminée."
        : decalee ? `Livraison décalée à ${heure} (créneau demandé ${formaterCreneauLivraison(mission.heureDemandee)}) · ${mission.lieu}`
        : `Livraison prévue à ${heure} · ${mission.lieu}`;
    elements.badge.textContent = echec ? "Livraison échouée" : annulee ? "Livraison annulée" : enAttente ? "✓ Commande payée"
        : livree ? "✓ Livraison effectuée" : "✓ Un livreur a accepté";
    elements.titreStatut.textContent = echec ? "Problème de livraison" : annulee ? "Commande annulée"
        : creation ? "Création de la livraison" : enAttente ? "Recherche d’un livreur"
        : livree ? "Commande livrée" : `Livraison prévue à ${heure}`;
    elements.texteStatut.textContent = echec ? incident.consequence
        : annulee ? "Le suivi de cette commande est terminé."
        : mission.annulationDemandee ? "Annulation demandée : elle sera confirmée dès que le service de livraison répond."
        : creation ? "Le service de livraison n’a pas encore confirmé la course, PolyMiam réessaie automatiquement."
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
    if (["CREATION", "PENDING"].includes(statutPrecedent) && ["ACCEPTED", "PICKED_UP"].includes(mission.statut)) {
        elements.notification.textContent = `Un livreur a accepté votre livraison : ${mission.livreur?.nom || "suivi disponible"}.`;
    }
    statutPrecedent = mission.statut;
    synchroniserEcoute(mission);
}

function synchroniserEcoute(mission) {
    window.clearTimeout(attenteMission);
    attenteMission = null;
    const terminee = ["DELIVERED", "FAILED", "CANCELLED"].includes(mission.statut);
    if (terminee || !mission.followId) {
        window.clearTimeout(attenteSecours);
        arreterEcoute?.();
        arreterEcoute = null;
        followIdEcoute = null;
        // Avant l'acceptation, le followId n'existe pas encore : on le demande ponctuellement à COO.
        if (!terminee) attenteMission = window.setTimeout(actualiser, 5_000);
        return;
    }
    if (followIdEcoute === mission.followId) return;
    window.clearTimeout(attenteSecours);
    arreterEcoute?.();
    followIdEcoute = mission.followId;
    arreterEcoute = ecouterSuivi(mission.followId, {
        // La lecture à la connexion rattrape les événements émis pendant une coupure.
        connexion: () => {
            window.clearTimeout(attenteSecours);
            attenteSecours = null;
            actualiser();
        },
        deconnexion: () => {
            // Si le broker est coupé, on garde un suivi dégradé sans revenir au polling à 1 s.
            if (attenteSecours) return;
            function secours() {
                if (followIdEcoute !== mission.followId) return;
                actualiser();
                attenteSecours = window.setTimeout(secours, 10_000);
            }
            attenteSecours = window.setTimeout(secours, 10_000);
        },
        message: (corps, entetes) => {
            let evenement;
            try {
                evenement = JSON.parse(corps);
            } catch {
                return;
            }
            if (evenement.FollowId?.toLowerCase() !== followIdEcoute?.toLowerCase()) return;
            if (evenement.Position) {
                // Les événements .NET gardent la casse PascalCase ; l'API COO utilise camelCase.
                const position = {
                    latitude: evenement.Position.Latitude,
                    longitude: evenement.Position.Longitude,
                    name: evenement.Position.Name
                };
                if (!estPositionValide(position) || !missionCourante?.livreur) return;
                missionCourante.livreur.position = position;
                if (missionCourante.statut === "PICKED_UP") {
                    if (repereLivreur) repereLivreur.setLatLng(coordonnees(position));
                    else afficherCarte(missionCourante);
                }
            } else {
                // Pickup, fin et échec sont publiés juste avant la mise à jour de la mission PS7.
                window.clearTimeout(attenteEvenement);
                const attendu = { DeliveryPickedUp: "PICKED_UP", DeliveryCompleted: "DELIVERED", DeliveryFailed: "FAILED" }[entetes.type];
                let tentatives = 0;
                async function relireEtape() {
                    await actualiser();
                    const atteint = missionCourante?.statut === attendu
                        || (attendu === "FAILED" && missionCourante?.statut === "CANCELLED");
                    if (attendu && !atteint && ++tentatives < 4)
                        attenteEvenement = window.setTimeout(relireEtape, 1_000);
                }
                attenteEvenement = window.setTimeout(relireEtape, 400);
            }
        }
    });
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
        // le COO annule la mission chez PS7 puis rembourse ; il refuse après 5 s ou une fois le repas récupéré
        const commande = await annulerCommande(orderId);
        await actualiser();
        elements.notification.textContent = commande.status === "CANCELLED"
            ? "Commande annulée, votre paiement est remboursé."
            : "Annulation demandée : elle sera confirmée dès que le service de livraison répond.";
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
    document.addEventListener("visibilitychange", () => {
        if (!document.hidden) actualiser();
    });
    window.addEventListener("pagehide", () => {
        arreterEcoute?.();
        window.clearTimeout(attenteMission);
        window.clearTimeout(attenteEvenement);
        window.clearTimeout(attenteSecours);
    }, { once: true });
}

import { ouvrirModale } from "/components/modale/modale.js";
import { Plan, positionValide } from "/components/plan/plan.js";
import { ErreurApi } from "/utils/api/client.js";
import {
    accepterMission, avancer, changerStatut, confirmerLivraison, confirmerRecuperation, envoyerPosition,
    lireDetailsMission, lireMoi, listerMesMissions, listerMissionsEnAttente, signalerEchec
} from "/utils/api/livreur.js";
import { formaterHeure, formaterPrix } from "/utils/format.js";
import { LIEUX_LIVRAISON } from "/utils/lieux.js";
import { lire, ecrire } from "/utils/stockage.js";

// pour la démo : un trajet prend 3 s, peu importe la distance
const DUREE_TRAJET = 3_000;
const POINTS_TRAJET = 20;
const ACTUALISATION = 2_000;
// en dessous on considère que le livreur est arrivé
const DISTANCE_ARRIVEE = 25;
const CLE_DEPART = "polymiam.livreur-depart";
// trajets gardés pour retrouver le tracé et les stations après un rechargement de la page
const CLE_TRAJETS = "polymiam.livreur-trajets";
// noms des étapes vélo donnés par le RoutingService
const PRISE_VELO = "Prise vélo station ";
const DEPOT_VELO = "Dépôt vélo station ";

const elements = {
    chargement: document.getElementById("livreur-chargement"),
    erreur: document.getElementById("livreur-erreur"),
    texteErreur: document.getElementById("texte-erreur"),
    contenu: document.getElementById("livreur-contenu"),
    titre: document.getElementById("titre-livreur"),
    sousTitre: document.getElementById("sous-titre-livreur"),
    badge: document.getElementById("badge-statut"),
    texteBadge: document.getElementById("texte-badge"),
    depart: document.getElementById("choix-depart"),
    boutonStatut: document.getElementById("bouton-statut"),
    course: document.getElementById("bloc-course"),
    titreCourse: document.getElementById("titre-course"),
    texteCourse: document.getElementById("texte-course"),
    etapes: document.getElementById("etapes-course"),
    boutonCourse: document.getElementById("bouton-course"),
    boutonEchec: document.getElementById("bouton-echec"),
    details: document.getElementById("bloc-details"),
    titreDetails: document.getElementById("titre-details"),
    infosDetails: document.getElementById("infos-details"),
    alerteDetails: document.getElementById("alerte-details"),
    boutonAccepter: document.getElementById("bouton-accepter"),
    missions: document.getElementById("bloc-missions"),
    liste: document.getElementById("liste-missions"),
    vide: document.getElementById("vide-missions"),
    compteur: document.getElementById("compteur-missions"),
    notification: document.getElementById("notification"),
    modaleEchec: document.getElementById("modale-echec")
};

const plan = new Plan(document.getElementById("carte-livreur"), document.getElementById("carte-secours"));

let moi = null;
let course = null;
let enAttente = [];
let missionOuverte = null;
// trajets calculés par le RoutingService, gardés pour l'animation après l'acceptation
// { points, suitLaRoute, velo } : le tracé ORS s'il y en a un, sinon les étapes reliées en ligne droite,
// et les stations JCDecaux si le trajet se fait en Vélo'v
const trajets = new Map(Object.entries(lire(CLE_TRAJETS) ?? {}));

function garderTrajets() {
    ecrire(CLE_TRAJETS, Object.fromEntries(trajets));
}

// "10006 - CHARPENNES" -> "CHARPENNES"
function nomStation(etape, prefixe) {
    return etape.name.slice(prefixe.length).replace(/^\d+\s*-\s*/, "");
}

function stationsVelo(route) {
    const etapes = route?.steps ?? [];
    const prise = etapes.find(etape => etape.name?.startsWith(PRISE_VELO));
    const depot = etapes.find(etape => etape.name?.startsWith(DEPOT_VELO));
    if (!prise || !depot) return null;
    return {
        prise: { nom: nomStation(prise, PRISE_VELO), position: prise.position },
        depot: { nom: nomStation(depot, DEPOT_VELO), position: depot.position }
    };
}

// route : restaurant -> client ; approche : position du livreur -> restaurant, à pied par les rues
function trajetDepuis(job, route, approche) {
    const chemin = route?.path ?? [];
    const velo = stationsVelo(route);
    const versRestaurant = approche?.path?.length >= 2 ? approche.path : null;
    return chemin.length >= 2
        ? { points: chemin, suitLaRoute: true, velo, approche: versRestaurant }
        : { points: [job.request.pickup, ...(route?.steps ?? []).map(step => step.position), job.request.dropoff], suitLaRoute: false, velo, approche: versRestaurant };
}
let occupe = false;

/* ---------- Petits utilitaires ---------- */

function attendre(ms) {
    return new Promise(resoudre => window.setTimeout(resoudre, ms));
}

function distance(a, b) {
    const rayon = 6_371_000;
    const rad = degres => degres * Math.PI / 180;
    const dLat = rad(b.latitude - a.latitude);
    const dLon = rad(b.longitude - a.longitude);
    const h = Math.sin(dLat / 2) ** 2 + Math.cos(rad(a.latitude)) * Math.cos(rad(b.latitude)) * Math.sin(dLon / 2) ** 2;
    return 2 * rayon * Math.asin(Math.sqrt(h));
}

function estArrive(position, cible) {
    return positionValide(position) && positionValide(cible) && distance(position, cible) <= DISTANCE_ARRIVEE;
}

// TimeSpan .NET : "hh:mm:ss" ou "j.hh:mm:ss"
function minutes(duree) {
    const morceaux = /^(?:(\d+)\.)?(\d+):(\d+):(\d+)/.exec(duree ?? "");
    if (!morceaux) return null;
    const [jours, h, m, s] = morceaux.slice(1).map(valeur => Number(valeur ?? 0));
    return Math.round(jours * 1440 + h * 60 + m + s / 60);
}

function nomLieu(position, secours) {
    return position?.name || secours;
}

function message(cause) {
    return cause instanceof ErreurApi ? cause.message : "Une erreur inattendue est survenue.";
}

function notifier(texte, erreur = false) {
    elements.notification.textContent = texte;
    elements.notification.classList.toggle("livreur__notification--erreur", erreur);
}

function lieuDepart() {
    return LIEUX_LIVRAISON.find(lieu => lieu.id === elements.depart.value) ?? LIEUX_LIVRAISON[0];
}

/* ---------- Affichage ---------- */

const LIBELLES_STATUT = { AVAILABLE: "Disponible", DELIVERING: "En livraison", OFFLINE: "Hors ligne" };

function afficherStatut() {
    const enLigne = moi.status !== "OFFLINE";
    elements.titre.textContent = `Bonjour ${moi.name}`;
    elements.sousTitre.textContent = course ? "Une livraison est en cours."
        : enLigne ? "Vous êtes en ligne : les nouvelles missions apparaissent ici." : "Passez en ligne pour recevoir des missions.";
    elements.texteBadge.textContent = LIBELLES_STATUT[moi.status] ?? moi.status;
    elements.badge.classList.toggle("badge--neutre", !enLigne);
    elements.boutonStatut.textContent = enLigne ? "Passer hors ligne" : "Passer en ligne";
    elements.boutonStatut.className = `bouton bouton--large ${enLigne ? "bouton--secondaire" : "bouton--principal"}`;
    elements.boutonStatut.disabled = Boolean(course) || occupe;
    elements.depart.disabled = Boolean(course) || occupe;
}

function ajouterEtape(libelle, etat) {
    const item = document.createElement("li");
    item.className = `livreur__etape livreur__etape--${etat}`;
    const marque = document.createElement("span");
    marque.className = "livreur__etape-marque";
    marque.setAttribute("aria-hidden", "true");
    marque.textContent = etat === "terminee" ? "✓" : "";
    const texte = document.createElement("span");
    texte.textContent = libelle;
    item.append(marque, texte);
    elements.etapes.append(item);
}

// où on en est : 0 aller au resto, 1 récupérer, 2 aller chez le client, 3 confirmer
function etapeCourse() {
    const { pickup, dropoff } = course.request;
    if (course.status === "ACCEPTED") {
        return estArrive(moi.position, pickup) ? 1 : 0;
    }
    return estArrive(moi.position, dropoff) ? 3 : 2;
}

const ACTIONS = ["Partir vers le restaurant", "J’ai récupéré le repas", "Partir vers le client", "Confirmer la livraison"];

function afficherCourse() {
    elements.course.hidden = !course;
    elements.missions.hidden = Boolean(course) || moi.status === "OFFLINE";
    if (!course) return;
    elements.details.hidden = true;

    const { pickup, dropoff } = course.request;
    const etape = etapeCourse();
    elements.titreCourse.textContent = `${nomLieu(pickup, "Restaurant")} → ${nomLieu(dropoff, "Client")}`;
    elements.texteCourse.textContent = `${course.request.itemCount} article${course.request.itemCount > 1 ? "s" : ""} · `
        + `${formaterPrix(course.price)} · à livrer avant ${formaterHeure(course.deadline)}`;
    elements.etapes.replaceChildren();
    ajouterEtape(`Aller à ${nomLieu(pickup, "au restaurant")}`, etape > 0 ? "terminee" : "active");
    ajouterEtape("Récupérer le repas", etape > 1 ? "terminee" : etape === 1 ? "active" : "a-venir");
    const velo = trajets.get(course.id)?.velo;
    if (velo) {
        ajouterEtape(`Prendre un Vélo'v à la station ${velo.prise.nom}`, etape > 2 ? "terminee" : etape === 2 ? "active" : "a-venir");
        ajouterEtape(`Déposer le vélo à la station ${velo.depot.nom}`, etape > 2 ? "terminee" : "a-venir");
    }
    ajouterEtape(`Aller à ${nomLieu(dropoff, "chez le client")}`, etape > 2 ? "terminee" : etape === 2 && !velo ? "active" : "a-venir");
    ajouterEtape("Remettre la commande", etape === 3 ? "active" : "a-venir");
    elements.boutonCourse.textContent = occupe ? (etape === 2 && velo ? "À vélo…" : "En route…")
        : etape === 2 && velo ? "Partir vers le client en Vélo'v" : ACTIONS[etape];
    elements.boutonCourse.disabled = occupe;
    elements.boutonEchec.disabled = occupe;
}

let signatureListe = "";

function afficherMissions() {
    // on ne refait la liste que si elle a changé, sinon le bouton sous la souris disparaît
    const signature = enAttente.map(job => job.id).join();
    if (signature === signatureListe) return;
    signatureListe = signature;
    elements.liste.replaceChildren(...enAttente.map(job => {
        const item = document.createElement("li");
        item.className = "livreur__mission";
        const titre = document.createElement("p");
        titre.className = "livreur__mission-titre";
        titre.textContent = `${nomLieu(job.request.pickup, "Restaurant")} → ${nomLieu(job.request.dropoff, "Client")}`;
        const resume = document.createElement("p");
        resume.className = "texte-discret livreur__mission-resume";
        resume.textContent = `${Math.round(job.distance)} m · ${formaterPrix(job.price)} · avant ${formaterHeure(job.deadline)}`;
        const bouton = document.createElement("button");
        bouton.type = "button";
        bouton.className = "bouton bouton--secondaire livreur__voir";
        bouton.textContent = "Voir";
        bouton.addEventListener("click", () => ouvrirMission(job));
        item.append(titre, resume, bouton);
        return item;
    }));
    elements.vide.hidden = enAttente.length > 0;
    elements.compteur.textContent = enAttente.length ? `${enAttente.length}` : "";
}

function afficherCarte() {
    const cles = new Set(["moi"]);
    const points = [];
    if (positionValide(moi.position)) {
        plan.placer("moi", moi.position, `${moi.name} (vous)`, "livreur");
        points.push(moi.position);
    }
    const jobs = course ? [course] : missionOuverte ? [missionOuverte.job] : enAttente;
    for (const job of jobs) {
        plan.placer(`retrait-${job.id}`, job.request.pickup, nomLieu(job.request.pickup, "Restaurant"));
        cles.add(`retrait-${job.id}`);
        points.push(job.request.pickup);
        if (course || missionOuverte) {
            plan.placer(`depot-${job.id}`, job.request.dropoff, nomLieu(job.request.dropoff, "Client"), "destination");
            cles.add(`depot-${job.id}`);
            points.push(job.request.dropoff);
        }
    }
    const trajet = trajets.get((course ?? missionOuverte?.job)?.id);
    if (trajet) {
        plan.tracer("trajet", trajet.points, trajet.suitLaRoute);
        cles.add("trajet");
        // le chemin jusqu'au restaurant, tant que le repas n'est pas récupéré
        if (trajet.approche && (!course || course.status === "ACCEPTED")) {
            plan.tracer("approche", trajet.approche, true, true);
            cles.add("approche");
        }
        if (trajet.velo) {
            plan.placer("velo-prise", trajet.velo.prise.position, `Vélo'v · prise · ${trajet.velo.prise.nom}`, "station");
            plan.placer("velo-depot", trajet.velo.depot.position, `Vélo'v · dépôt · ${trajet.velo.depot.nom}`, "station");
            cles.add("velo-prise");
            cles.add("velo-depot");
        }
    }
    plan.garder(cles);
    plan.cadrer(points);
}

function afficher() {
    afficherStatut();
    afficherCourse();
    if (!course) afficherMissions();
    afficherCarte();
}

/* ---------- Données ---------- */

async function actualiser() {
    if (occupe || document.hidden) return;
    try {
        moi = await lireMoi();
        const mesMissions = await listerMesMissions();
        const avant = course?.id;
        course = mesMissions[0] ?? null;
        const nouvelleCourse = course && course.id !== avant;
        enAttente = moi.status !== "OFFLINE" && !course ? await listerMissionsEnAttente() : [];
        if (missionOuverte && !enAttente.some(job => job.id === missionOuverte.job.id)) {
            fermerMission();
            notifier("Cette mission a été prise par un autre livreur.", true);
        }
        afficher();
        if (elements.notification.textContent.startsWith("Actualisation impossible")) notifier("");
        elements.chargement.hidden = true;
        elements.erreur.hidden = true;
        elements.contenu.hidden = false;
        plan.redimensionner();
        // une fois la page affichée, sinon la carte fait 0 px et Leaflet zoome au maximum
        if (nouvelleCourse) plan.cadrer([moi.position, course.request.pickup, course.request.dropoff], true);
    } catch (cause) {
        if (!moi) {
            elements.chargement.hidden = true;
            elements.texteErreur.textContent = message(cause);
            elements.erreur.hidden = false;
        } else {
            notifier(`Actualisation impossible. ${message(cause)}`, true);
        }
    }
}

async function avecOccupation(action) {
    occupe = true;
    notifier("");
    afficher();
    try {
        await action();
    } catch (cause) {
        notifier(message(cause), true);
    } finally {
        occupe = false;
        await actualiser();
    }
}

/* ---------- Mission proposée ---------- */

async function ouvrirMission(job) {
    missionOuverte = { job, details: null };
    elements.details.hidden = false;
    elements.missions.hidden = true;
    elements.titreDetails.textContent = `${nomLieu(job.request.pickup, "Restaurant")} → ${nomLieu(job.request.dropoff, "Client")}`;
    elements.infosDetails.replaceChildren();
    elements.alerteDetails.hidden = true;
    elements.boutonAccepter.disabled = true;
    ajouterInfo("Calcul du trajet", "…");
    plan.cadrer([moi.position, job.request.pickup, job.request.dropoff], true);
    afficherCarte();
    try {
        const details = await lireDetailsMission(job.id);
        if (missionOuverte?.job.id !== job.id) return;
        missionOuverte.details = details;
        const trajet = trajetDepuis(job, details.route, details.approach);
        trajets.set(job.id, trajet);
        garderTrajets();
        elements.infosDetails.replaceChildren();
        ajouterInfo("Rémunération", formaterPrix(job.price));
        ajouterInfo("Mode", trajet.velo ? "Vélo'v (JCDecaux)" : "À pied");
        if (trajet.velo) {
            ajouterInfo("Prendre le vélo", `Station ${trajet.velo.prise.nom}`);
            ajouterInfo("Déposer le vélo", `Station ${trajet.velo.depot.nom}`);
        }
        if (details.approach?.path?.length >= 2) {
            ajouterInfo("Jusqu'au restaurant", `${Math.round(details.approach.distance)} m · ${minutes(details.approach.duration) ?? "?"} min à pied`);
        }
        ajouterInfo("Trajet", `${Math.round(details.route?.distance ?? job.distance)} m · ${minutes(details.route?.duration) ?? "?"} min`);
        ajouterInfo("Tournée complète", `${minutes(details.tour?.duration) ?? "?"} min`);
        ajouterInfo("À livrer avant", formaterHeure(job.deadline));
        if (details.groupedJobIds?.length) {
            ajouterInfo("Regroupement", `${details.groupedJobIds.length} autre${details.groupedJobIds.length > 1 ? "s" : ""} mission${details.groupedJobIds.length > 1 ? "s" : ""} sur le chemin`);
        }
        if (!details.deadlinesRespected) {
            elements.alerteDetails.textContent = "Attention : avec cette mission, une heure de livraison promise risque d’être dépassée.";
            elements.alerteDetails.hidden = false;
        }
        elements.boutonAccepter.disabled = false;
        afficherCarte();
    } catch (cause) {
        if (missionOuverte?.job.id !== job.id) return;
        elements.infosDetails.replaceChildren();
        elements.alerteDetails.textContent = message(cause);
        elements.alerteDetails.hidden = false;
    }
}

function ajouterInfo(libelle, valeur) {
    const ligne = document.createElement("div");
    ligne.className = "livreur__info";
    const terme = document.createElement("dt");
    terme.className = "texte-discret";
    terme.textContent = libelle;
    const definition = document.createElement("dd");
    definition.textContent = valeur;
    ligne.append(terme, definition);
    elements.infosDetails.append(ligne);
}

function fermerMission() {
    missionOuverte = null;
    elements.details.hidden = true;
    elements.missions.hidden = Boolean(course) || moi?.status === "OFFLINE";
    if (moi) afficherCarte();
}

/* ---------- Trajet simulé ---------- */

// découpe le chemin en POINTS_TRAJET positions à intervalles réguliers
function echantillonner(chemin) {
    const valides = chemin.filter(positionValide);
    if (valides.length < 2) return valides;
    const longueurs = valides.slice(1).map((point, i) => distance(valides[i], point));
    const total = longueurs.reduce((a, b) => a + b, 0) || 1;
    const resultat = [];
    for (let i = 1; i <= POINTS_TRAJET; i++) {
        let reste = total * i / POINTS_TRAJET;
        let segment = 0;
        while (segment < longueurs.length - 1 && reste > longueurs[segment]) {
            reste -= longueurs[segment];
            segment++;
        }
        const t = longueurs[segment] ? Math.min(1, reste / longueurs[segment]) : 1;
        const [a, b] = [valides[segment], valides[segment + 1]];
        resultat.push({
            latitude: a.latitude + (b.latitude - a.latitude) * t,
            longitude: a.longitude + (b.longitude - a.longitude) * t
        });
    }
    return resultat;
}

async function rouler(chemin, nomCible) {
    const points = echantillonner(chemin);
    const pause = DUREE_TRAJET / Math.max(points.length, 1);
    for (const [index, point] of points.entries()) {
        const position = { ...point, name: index === points.length - 1 ? nomCible : null };
        moi.position = position;
        plan.placer("moi", position, `${moi.name} (vous)`, "livreur");
        await Promise.all([avancer(course.followId, position), attendre(pause)]);
    }
}

async function faireEtape() {
    const { pickup, dropoff } = course.request;
    const etape = etapeCourse();
    await avecOccupation(async () => {
        if (etape === 0) {
            // par les rues si on a le trajet d'approche, sinon tout droit
            const approche = trajets.get(course.id)?.approche;
            await rouler(approche ? [moi.position, ...approche.slice(1)] : [moi.position, pickup], pickup.name);
            notifier(`Arrivé à ${nomLieu(pickup, "au restaurant")}.`);
        } else if (etape === 1) {
            course = await confirmerRecuperation(course.followId);
            notifier("Repas récupéré, le client est prévenu.");
        } else if (etape === 2) {
            const trajet = trajets.get(course.id);
            await rouler(trajet ? [moi.position, ...trajet.points.slice(1)] : [moi.position, dropoff], dropoff.name);
            notifier(`Arrivé à ${nomLieu(dropoff, "chez le client")}.`);
        } else {
            await confirmerLivraison(course.followId);
            trajets.delete(course.id);
            garderTrajets();
            notifier("Livraison terminée, merci !");
        }
    });
}

/* ---------- Évènements ---------- */

elements.depart.replaceChildren(...LIEUX_LIVRAISON.map(lieu => new Option(lieu.titre, lieu.id)));
elements.depart.value = lire(CLE_DEPART) ?? LIEUX_LIVRAISON[0].id;

elements.depart.addEventListener("change", () => {
    ecrire(CLE_DEPART, elements.depart.value);
    if (moi && moi.status !== "OFFLINE") {
        avecOccupation(async () => {
            const lieu = lieuDepart();
            moi = await envoyerPosition({ ...lieu.position, name: lieu.titre });
        });
    }
});

elements.boutonStatut.addEventListener("click", () => avecOccupation(async () => {
    if (moi.status === "OFFLINE") {
        const lieu = lieuDepart();
        await envoyerPosition({ ...lieu.position, name: lieu.titre });
        moi = await changerStatut("AVAILABLE");
        notifier(`Vous êtes en ligne à ${lieu.titre}.`);
    } else {
        fermerMission();
        moi = await changerStatut("OFFLINE");
        notifier("Vous êtes hors ligne.");
    }
}));

elements.boutonCourse.addEventListener("click", () => {
    if (course && !occupe) faireEtape();
});

elements.boutonEchec.addEventListener("click", async () => {
    if (!course || occupe) return;
    if (await ouvrirModale(elements.modaleEchec) !== "echec") return;
    await avecOccupation(async () => {
        await signalerEchec(course.followId);
        trajets.delete(course.id);
        garderTrajets();
        notifier("Échec signalé. Vous êtes de nouveau disponible.");
    });
});

elements.boutonAccepter.addEventListener("click", () => {
    if (!missionOuverte || occupe) return;
    const { job } = missionOuverte;
    avecOccupation(async () => {
        await accepterMission(job.id);
        missionOuverte = null;
        elements.details.hidden = true;
        notifier("Mission acceptée : direction le restaurant.");
    });
});

document.getElementById("bouton-fermer").addEventListener("click", fermerMission);
document.getElementById("livreur-reessayer").addEventListener("click", () => {
    elements.erreur.hidden = true;
    elements.chargement.hidden = false;
    actualiser();
});

actualiser();
const minuterie = window.setInterval(actualiser, ACTUALISATION);
document.addEventListener("visibilitychange", () => {
    if (!document.hidden) actualiser();
});
window.addEventListener("pagehide", () => window.clearInterval(minuterie), { once: true });

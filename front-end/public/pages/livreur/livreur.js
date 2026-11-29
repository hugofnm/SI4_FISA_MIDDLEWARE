import { ouvrirModale } from "/components/modale/modale.js";
import { Plan, positionValide } from "/components/plan/plan.js";
import { ErreurApi } from "/utils/api/client.js";
import {
    accepterMission, avancer, changerStatut, confirmerLivraison, confirmerRecuperation, envoyerPosition,
    lireDetailsMission, lireMoi, lireTournee, listerMesMissions, listerMissionsEnAttente, signalerEchec
} from "/utils/api/livreur.js";
import { formaterHeure, formaterPrix } from "/utils/format.js";
import { RENDEZ_VOUS } from "/utils/lieux.js";
import { lire, ecrire } from "/utils/stockage.js";

// pour la démo : un trajet prend 3 s, peu importe la distance
const DUREE_TRAJET = 3_000;
const POINTS_TRAJET = 20;
const ACTUALISATION = 2_000;
// en dessous on considère que le livreur est arrivé
const DISTANCE_ARRIVEE = 25;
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
    boutonStatut: document.getElementById("bouton-statut"),
    course: document.getElementById("bloc-course"),
    surTitreCourse: document.getElementById("sur-titre-course"),
    listeCourses: document.getElementById("liste-courses"),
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
    modaleEchec: document.getElementById("modale-echec"),
    raisonEchec: document.getElementById("raison-echec")
};

const plan = new Plan(document.getElementById("carte-livreur"), document.getElementById("carte-secours"));

let moi = null;
// PS7 laisse un livreur accepter plusieurs missions : mesCourses les garde toutes (par heure limite),
// course est celle dont on affiche les étapes
let mesCourses = [];
let course = null;
let enAttente = [];
let missionOuverte = null;
// après une acceptation, la carte se recadre sur toutes les livraisons
let recadrer = false;
// trajets calculés par le RoutingService, gardés pour l'animation après l'acceptation
// { points, suitLaRoute, velo, approche, veloApproche } : le tracé ORS s'il y en a un, sinon les étapes reliées
// en ligne droite, et les stations JCDecaux si le trajet (ou l'approche du restaurant) se fait en Vélo'v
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

// route : restaurant -> client ; approche : position du livreur -> restaurant ; chacun à pied ou en Vélo'v
function trajetDepuis(job, route, approche) {
    const chemin = route?.path ?? [];
    const commun = {
        velo: stationsVelo(route),
        approche: approche?.path?.length >= 2 ? approche.path : null,
        veloApproche: stationsVelo(approche)
    };
    return chemin.length >= 2
        ? { points: chemin, suitLaRoute: true, ...commun }
        : { points: [job.request.pickup, ...(route?.steps ?? []).map(step => step.position), job.request.dropoff], suitLaRoute: false, ...commun };
}
let occupe = false;

// plusieurs livraisons : PS7 calcule une seule tournée optimisée (ordre des restaurants et des clients mélangés)
// arrets : [{ job, recuperation, position, chemin, velo }] dans l'ordre, le premier est celui où on va
let tournee = null;
// état des livraisons pour lequel la tournée a été calculée : on ne la redemande que s'il change
let signatureTournee = "";

// l'index du chemin le plus proche de l'arrêt (le tracé ORS ne passe pas pile dessus)
function indexArret(chemin, depart, arret) {
    let meilleur = depart;
    for (let i = depart; i < chemin.length; i++) {
        if (distance(chemin[i], arret) < distance(chemin[meilleur], arret)) meilleur = i;
        if (distance(chemin[i], arret) <= DISTANCE_ARRIVEE) return i;
    }
    return meilleur;
}

// découpe la tournée renvoyée par PS7 en arrêts ("Pickup job x" / "Dropoff job x"), chacun avec son bout de tracé
function arretsDepuis(route) {
    const arrets = [];
    let etapesTroncon = [];
    let debut = 0;
    for (const step of route.steps ?? []) {
        const morceaux = /^(Pickup|Dropoff) job (.+)$/.exec(step.name ?? "");
        if (!morceaux) {
            etapesTroncon.push(step);
            continue;
        }
        const job = mesCourses.find(mission => mission.id === morceaux[2]);
        const fin = indexArret(route.path ?? [], debut, step.position);
        if (job) {
            arrets.push({
                job,
                recuperation: morceaux[1] === "Pickup",
                position: step.position,
                chemin: (route.path ?? []).slice(debut, fin + 1),
                velo: stationsVelo({ steps: etapesTroncon })
            });
        }
        etapesTroncon = [];
        debut = fin;
    }
    return arrets;
}

async function actualiserTournee() {
    const signature = mesCourses.length > 1 ? JSON.stringify(mesCourses.map(job => [job.id, job.status])) : "";
    if (!signature) {
        tournee = null;
        signatureTournee = "";
        return;
    }
    if (signature === signatureTournee) return;
    signatureTournee = signature;
    // l'ancienne ne correspond plus aux livraisons : on ne la montre pas pendant le calcul
    tournee = null;
    try {
        const arrets = arretsDepuis(await lireTournee());
        tournee = arrets.length ? { arrets } : null;
    } catch {
        // sans tournée on garde l'affichage livraison par livraison, on réessaiera à la prochaine actualisation
        tournee = null;
        signatureTournee = "";
    }
}

// la tournée part du dernier état connu : l'arrêt où on est déjà ne compte plus pour le tracé restant
function arretsRestants() {
    if (!tournee) return [];
    const [premier, ...suite] = tournee.arrets;
    return estArrive(moi.position, premier.position) ? suite : tournee.arrets;
}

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

function pluriel(nombre, mot) {
    return `${nombre} ${mot}${nombre > 1 ? "s" : ""}`;
}

function libelleTrajet(job) {
    return `${nomLieu(job.request.pickup, "Restaurant")} → ${nomLieu(job.request.dropoff, "Client")}`;
}

function parHeureLimite(a, b) {
    return new Date(a.deadline) - new Date(b.deadline);
}

/* ---------- Affichage ---------- */

const LIBELLES_STATUT = { AVAILABLE: "Disponible", DELIVERING: "En livraison", OFFLINE: "Hors ligne" };

function afficherStatut() {
    const enLigne = moi.status !== "OFFLINE";
    elements.titre.textContent = `Bonjour ${moi.name}`;
    elements.sousTitre.textContent = mesCourses.length
        ? `${pluriel(mesCourses.length, "livraison")} en cours. Vous pouvez accepter d’autres missions.`
        : enLigne ? "Vous êtes en ligne : les nouvelles missions apparaissent ici." : "Passez en ligne pour recevoir des missions.";
    elements.texteBadge.textContent = LIBELLES_STATUT[moi.status] ?? moi.status;
    elements.badge.classList.toggle("badge--neutre", !enLigne);
    elements.boutonStatut.textContent = enLigne ? "Passer hors ligne" : "Passer en ligne";
    elements.boutonStatut.className = `bouton bouton--large ${enLigne ? "bouton--secondaire" : "bouton--principal"}`;
    elements.boutonStatut.disabled = Boolean(course) || occupe;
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

// le tracé (et le Vélo'v) part du restaurant ; si le livreur a récupéré une autre commande depuis, il va tout droit
function trajetSuivi(etape) {
    const trajet = trajets.get(course.id);
    return etape === 2 && !estArrive(moi.position, course.request.pickup) ? null : trajet;
}

const ETATS_COURSE = { ACCEPTED: "Repas à récupérer", PICKED_UP: "Repas récupéré" };
let signatureCourses = "";

function afficherListeCourses() {
    const plusieurs = mesCourses.length > 1;
    elements.surTitreCourse.textContent = plusieurs
        ? `${mesCourses.length} livraisons en cours${tournee ? " · tournée optimisée" : ""}` : "Livraison en cours";
    elements.listeCourses.hidden = !plusieurs;
    // comme pour les missions : on ne refait les boutons que si quelque chose a changé
    const signature = plusieurs ? JSON.stringify([mesCourses.map(job => [job.id, job.status]), course.id, occupe, Boolean(tournee)]) : "";
    if (signature === signatureCourses) return;
    signatureCourses = signature;
    elements.listeCourses.replaceChildren(...(plusieurs ? mesCourses : []).map(job => {
        const item = document.createElement("li");
        const bouton = document.createElement("button");
        bouton.type = "button";
        bouton.className = "livreur__course-choix";
        bouton.setAttribute("aria-pressed", String(job.id === course.id));
        // avec une tournée c'est elle qui choisit la livraison en cours
        bouton.disabled = occupe || Boolean(tournee);
        const titre = document.createElement("span");
        titre.className = "livreur__course-titre";
        titre.textContent = libelleTrajet(job);
        const etat = document.createElement("span");
        etat.className = "livreur__course-etat";
        etat.textContent = `${ETATS_COURSE[job.status] ?? job.status} · avant ${formaterHeure(job.deadline)}`;
        bouton.append(titre, etat);
        bouton.addEventListener("click", () => choisirCourse(job.id));
        item.append(bouton);
        return item;
    }));
}

function choisirCourse(id) {
    if (occupe || tournee || id === course?.id) return;
    course = mesCourses.find(job => job.id === id) ?? course;
    notifier("");
    afficher();
    // les boutons ont été refaits : on garde le focus sur celui choisi
    elements.listeCourses.querySelector('[aria-pressed="true"]')?.focus();
    plan.cadrer([moi.position, course.request.pickup, course.request.dropoff], true);
}

function afficherCourse() {
    elements.course.hidden = !course;
    // les missions disponibles restent visibles pendant une livraison, sauf quand on en regarde une
    elements.missions.hidden = Boolean(missionOuverte) || moi.status === "OFFLINE";
    if (!course) return;
    afficherListeCourses();

    const { pickup, dropoff } = course.request;
    const etape = etapeCourse();
    elements.titreCourse.textContent = libelleTrajet(course);
    elements.texteCourse.textContent = `${pluriel(course.request.itemCount, "article")} · `
        + `${formaterPrix(course.price)} · à livrer avant ${formaterHeure(course.deadline)}`;
    elements.etapes.replaceChildren();
    if (tournee) {
        afficherEtapesTournee(etape);
        return;
    }
    const veloAller = trajets.get(course.id)?.veloApproche;
    if (veloAller) {
        ajouterEtape(`Prendre un Vélo'v à la station ${veloAller.prise.nom}`, etape > 0 ? "terminee" : "active");
        ajouterEtape(`Déposer le vélo à la station ${veloAller.depot.nom}`, etape > 0 ? "terminee" : "a-venir");
    }
    ajouterEtape(`Aller à ${nomLieu(pickup, "au restaurant")}`, etape > 0 ? "terminee" : veloAller ? "a-venir" : "active");
    ajouterEtape("Récupérer le repas", etape > 1 ? "terminee" : etape === 1 ? "active" : "a-venir");
    const velo = trajetSuivi(etape)?.velo;
    if (velo) {
        ajouterEtape(`Prendre un Vélo'v à la station ${velo.prise.nom}`, etape > 2 ? "terminee" : etape === 2 ? "active" : "a-venir");
        ajouterEtape(`Déposer le vélo à la station ${velo.depot.nom}`, etape > 2 ? "terminee" : "a-venir");
    }
    ajouterEtape(`Aller à ${nomLieu(dropoff, "chez le client")}`, etape > 2 ? "terminee" : etape === 2 && !velo ? "active" : "a-venir");
    ajouterEtape("Remettre la commande", etape === 3 ? "active" : "a-venir");
    const aVelo = (etape === 0 && veloAller) || (etape === 2 && velo);
    elements.boutonCourse.textContent = occupe ? (aVelo ? "À vélo…" : "En route…")
        : etape === 0 && veloAller ? "Partir vers le restaurant en Vélo'v"
        : etape === 2 && velo ? "Partir vers le client en Vélo'v" : ACTIONS[etape];
    elements.boutonCourse.disabled = occupe;
    elements.boutonEchec.disabled = occupe;
}

// tous les arrêts de la tournée, seul le premier est en cours
function afficherEtapesTournee(etape) {
    tournee.arrets.forEach((arret, index) => {
        const lieu = nomLieu(arret.position, arret.recuperation ? "le restaurant" : "chez le client");
        const enCours = index === 0;
        const arrive = enCours && (etape === 1 || etape === 3);
        // deux commandes au même restaurant (ou même client) : on n'y va qu'une fois
        const precedent = tournee.arrets[index - 1];
        if (precedent && distance(precedent.position, arret.position) <= DISTANCE_ARRIVEE) {
            ajouterEtape(arret.recuperation ? `Récupérer le repas (${libelleTrajet(arret.job)})` : "Remettre la commande", "a-venir");
            return;
        }
        if (arret.velo) {
            ajouterEtape(`Vélo'v de ${arret.velo.prise.nom} à ${arret.velo.depot.nom}`, arrive ? "terminee" : enCours ? "active" : "a-venir");
        }
        ajouterEtape(`Aller à ${lieu}`, arrive ? "terminee" : enCours && !arret.velo ? "active" : "a-venir");
        ajouterEtape(arret.recuperation ? `Récupérer le repas (${libelleTrajet(arret.job)})` : "Remettre la commande",
            arrive ? "active" : "a-venir");
    });
    const velo = (etape === 0 || etape === 2) && tournee.arrets[0].velo;
    elements.boutonCourse.textContent = occupe ? (velo ? "À vélo…" : "En route…")
        : etape === 0 || etape === 2 ? `Partir vers ${nomLieu(tournee.arrets[0].position, "le prochain arrêt")}${velo ? " en Vélo'v" : ""}`
        : ACTIONS[etape];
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
    const placerMission = (job, avecRetrait, avecDepot) => {
        if (avecRetrait) {
            plan.placer(`retrait-${job.id}`, job.request.pickup, nomLieu(job.request.pickup, "Restaurant"));
            cles.add(`retrait-${job.id}`);
            points.push(job.request.pickup);
        }
        if (avecDepot) {
            plan.placer(`depot-${job.id}`, job.request.dropoff, nomLieu(job.request.dropoff, "Client"), "destination");
            cles.add(`depot-${job.id}`);
            points.push(job.request.dropoff);
        }
    };
    // mes livraisons : le restaurant tant que le repas n'est pas récupéré (toujours pour celle affichée)
    for (const job of mesCourses) placerMission(job, job.status === "ACCEPTED" || job.id === course?.id, true);
    if (missionOuverte) {
        placerMission(missionOuverte.job, true, true);
    } else {
        for (const job of enAttente) placerMission(job, true, false);
    }
    // la tournée : tout le chemin restant, le prochain tronçon en plus visible
    if (tournee && !missionOuverte) {
        const restants = arretsRestants();
        plan.tracer("trajet", restants.flatMap(arret => arret.chemin), true, true);
        cles.add("trajet");
        if (restants.length) {
            plan.tracer("approche", restants[0].chemin, true);
            cles.add("approche");
        }
        for (const [index, arret] of restants.entries()) {
            if (!arret.velo) continue;
            plan.placer(`tournee-prise-${index}`, arret.velo.prise.position, `Vélo'v · prise · ${arret.velo.prise.nom}`, "station");
            plan.placer(`tournee-depot-${index}`, arret.velo.depot.position, `Vélo'v · dépôt · ${arret.velo.depot.nom}`, "station");
            cles.add(`tournee-prise-${index}`);
            cles.add(`tournee-depot-${index}`);
        }
        plan.garder(cles);
        plan.cadrer(points);
        return;
    }
    // la mission qu'on regarde passe avant la livraison affichée
    const trajet = missionOuverte ? trajets.get(missionOuverte.job.id) : course ? trajetSuivi(etapeCourse()) : null;
    if (trajet) {
        plan.tracer("trajet", trajet.points, trajet.suitLaRoute);
        cles.add("trajet");
        // le chemin jusqu'au restaurant, tant que le repas n'est pas récupéré
        const versRestaurant = !course || course.status === "ACCEPTED";
        if (trajet.approche && versRestaurant) {
            plan.tracer("approche", trajet.approche, true, true);
            cles.add("approche");
        }
        if (trajet.veloApproche && versRestaurant) {
            plan.placer("approche-prise", trajet.veloApproche.prise.position, `Vélo'v · prise · ${trajet.veloApproche.prise.nom}`, "station");
            plan.placer("approche-depot", trajet.veloApproche.depot.position, `Vélo'v · dépôt · ${trajet.veloApproche.depot.nom}`, "station");
            cles.add("approche-prise");
            cles.add("approche-depot");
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
    afficherMissions();
    afficherCarte();
}

/* ---------- Données ---------- */

async function actualiser() {
    if (occupe || document.hidden) return;
    try {
        moi = await lireMoi();
        const avant = course?.id;
        mesCourses = (await listerMesMissions()).sort(parHeureLimite);
        // on reste sur la livraison choisie ; si elle est finie on passe à la plus pressée
        course = mesCourses.find(job => job.id === avant) ?? mesCourses[0] ?? null;
        // recalculée dès qu'une livraison est acceptée, récupérée ou terminée
        await actualiserTournee();
        if (tournee) course = mesCourses.find(job => job.id === tournee.arrets[0].job.id) ?? course;
        const nouvelleCourse = course && course.id !== avant;
        enAttente = moi.status !== "OFFLINE" ? await listerMissionsEnAttente() : [];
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
        if (nouvelleCourse) {
            plan.cadrer([moi.position, course.request.pickup, course.request.dropoff], true);
        } else if (recadrer) {
            plan.cadrer([moi.position, ...mesCourses.flatMap(job => [job.request.pickup, job.request.dropoff])], true);
        }
        recadrer = false;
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
    elements.titreDetails.textContent = libelleTrajet(job);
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
        // dans l'ordre du trajet : jusqu'au restaurant, puis jusqu'au client, chacun à pied ou en Vélo'v
        const mode = velo => velo ? "en Vélo'v" : "à pied";
        if (details.approach?.distance > 0) {
            ajouterInfo("Jusqu'au restaurant", `${Math.round(details.approach.distance)} m · ${minutes(details.approach.duration) ?? "?"} min ${mode(trajet.veloApproche)}`);
        }
        if (trajet.veloApproche) {
            ajouterInfo("Vélo'v jusqu'au restaurant", `${trajet.veloApproche.prise.nom} → ${trajet.veloApproche.depot.nom}`);
        }
        ajouterInfo("Jusqu'au client", `${Math.round(details.route?.distance ?? job.distance)} m · ${minutes(details.route?.duration) ?? "?"} min ${mode(trajet.velo)}`);
        if (trajet.velo) {
            ajouterInfo("Vélo'v jusqu'au client", `${trajet.velo.prise.nom} → ${trajet.velo.depot.nom}`);
        }
        // PS7 calcule la tournée avec les livraisons déjà acceptées
        const tournee = `${minutes(details.tour?.duration) ?? "?"} min`;
        const avec = mesCourses.length > 1 ? ` avec vos ${mesCourses.length} livraisons`
            : mesCourses.length === 1 ? " avec votre livraison en cours" : "";
        ajouterInfo("Tournée complète", `${tournee}${avec}`);
        ajouterInfo("À livrer avant", formaterHeure(job.deadline));
        if (details.groupedJobIds?.length) {
            ajouterInfo("Regroupement", `${details.groupedJobIds.length} autre${details.groupedJobIds.length > 1 ? "s" : ""} mission${details.groupedJobIds.length > 1 ? "s" : ""} sur le chemin`);
        }
        // en retard : l'acceptation reste possible, PS7 repousse l'heure promise à la fin de la tournée
        if (!details.deadlinesRespected) {
            const finTournee = Date.now() + (minutes(details.tour?.duration) ?? 0) * 60_000;
            elements.alerteDetails.textContent = `Avec vos livraisons en cours, l’heure promise ne peut pas être tenue : `
                + `si vous acceptez, la livraison sera décalée vers ${formaterHeure(finTournee)}.`;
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
    elements.missions.hidden = moi?.status === "OFFLINE";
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
    const arret = tournee?.arrets[0];
    await avecOccupation(async () => {
        if (arret && (etape === 0 || etape === 2)) {
            await rouler([moi.position, ...arret.chemin.slice(1)], arret.position.name);
            notifier(`Arrivé à ${nomLieu(arret.position, "l'arrêt")}.`);
        } else if (etape === 0) {
            // par les rues si on a le trajet d'approche, sinon tout droit
            const approche = trajets.get(course.id)?.approche;
            await rouler(approche ? [moi.position, ...approche.slice(1)] : [moi.position, pickup], pickup.name);
            notifier(`Arrivé à ${nomLieu(pickup, "au restaurant")}.`);
        } else if (etape === 1) {
            course = await confirmerRecuperation(course.followId);
            notifier("Repas récupéré, le client est prévenu.");
        } else if (etape === 2) {
            const trajet = trajetSuivi(etape);
            await rouler(trajet ? [moi.position, ...trajet.points.slice(1)] : [moi.position, dropoff], dropoff.name);
            notifier(`Arrivé à ${nomLieu(dropoff, "chez le client")}.`);
        } else {
            await confirmerLivraison(course.followId);
            trajets.delete(course.id);
            garderTrajets();
            notifier(`Livraison terminée, merci !${resteApres()}`);
        }
    });
}

// après avoir fini ou abandonné la livraison affichée
function resteApres() {
    const reste = mesCourses.length - 1;
    return reste > 0 ? ` Encore ${pluriel(reste, "livraison")} en cours.` : "";
}

/* ---------- Évènements ---------- */

elements.boutonStatut.addEventListener("click", () => avecOccupation(async () => {
    if (moi.status === "OFFLINE") {
        // sans position, PS7 ne le compterait pas pour les devis ; ensuite il se déplace avec ses livraisons
        await envoyerPosition({ ...RENDEZ_VOUS.position, name: RENDEZ_VOUS.titre });
        moi = await changerStatut("AVAILABLE");
        notifier("Vous êtes en ligne au point de rendez-vous des livreurs.");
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
        await signalerEchec(course.followId, elements.raisonEchec.value);
        trajets.delete(course.id);
        garderTrajets();
        const reste = resteApres();
        notifier(`Échec signalé.${reste || " Vous êtes de nouveau disponible."}`);
    });
});

elements.boutonAccepter.addEventListener("click", () => {
    if (!missionOuverte || occupe) return;
    const { job } = missionOuverte;
    avecOccupation(async () => {
        await accepterMission(job.id);
        missionOuverte = null;
        elements.details.hidden = true;
        recadrer = true;
        // on revient sur les missions disponibles pour pouvoir en prendre d'autres
        notifier(mesCourses.length
            ? "Mission acceptée, ajoutée à vos livraisons. Vous pouvez en accepter d’autres."
            : "Mission acceptée : direction le restaurant. Vous pouvez en accepter d’autres.");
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

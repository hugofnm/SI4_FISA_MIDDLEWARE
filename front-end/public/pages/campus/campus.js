import { Plan } from "/components/plan/plan.js";
import { ErreurApi } from "/utils/api/client.js";
import { lireSeuils, lireStatistiques, lireVueCampus, listerAlertes, modifierSeuils } from "/utils/api/campus.js";
import { formaterHeure, formaterPourcentage, formaterPrix } from "/utils/format.js";

const ACTUALISATION = 2_000;

const elements = {
    miseAJour: document.getElementById("mise-a-jour"),
    erreur: document.getElementById("campus-erreur"),
    texteErreur: document.getElementById("texte-erreur"),
    enLigne: document.getElementById("chiffre-en-ligne"),
    enLivraison: document.getElementById("chiffre-livraison"),
    enAttente: document.getElementById("chiffre-attente"),
    alertes: document.getElementById("chiffre-alertes"),
    tuileAlertes: document.getElementById("tuile-alertes"),
    commandes: document.getElementById("chiffre-commandes"),
    echecs: document.getElementById("chiffre-echecs"),
    tauxEchec: document.getElementById("chiffre-taux"),
    libelleTaux: document.getElementById("libelle-taux"),
    listeAlertes: document.getElementById("liste-alertes"),
    videAlertes: document.getElementById("vide-alertes"),
    listeLivreurs: document.getElementById("liste-livreurs"),
    videLivreurs: document.getElementById("vide-livreurs"),
    listeAttente: document.getElementById("liste-attente"),
    videAttente: document.getElementById("vide-attente"),
    formulaire: document.getElementById("formulaire-seuils"),
    taux: document.getElementById("seuil-taux"),
    echantillon: document.getElementById("seuil-echantillon"),
    aideRetard: document.getElementById("aide-retard"),
    retour: document.getElementById("retour-seuils")
};

const plan = new Plan(document.getElementById("carte-campus"), document.getElementById("carte-secours"));

const STATUTS_LIVREUR = { AVAILABLE: "Disponible", DELIVERING: "En livraison", OFFLINE: "Hors ligne" };
const STATUTS_MISSION = { ACCEPTED: "vers le restaurant", PICKED_UP: "repas récupéré" };
const TYPES_ALERTE = { HIGH_FAILURE_RATE: "Taux d’échec élevé", MAJOR_DELAY: "Retard important" };

let actualisationEnCours = false;
// incrémenté à chaque enregistrement des seuils : un bilan lu avant n'est plus affiché
let versionSeuils = 0;

function message(cause) {
    return cause instanceof ErreurApi ? cause.message : "Une erreur inattendue est survenue.";
}

function trajet(job) {
    return `${job.request.pickup?.name || "Restaurant"} → ${job.request.dropoff?.name || "Client"}`;
}

// variante : "", "neutre" ou "alerte"
function ligne(titre, detail, badge, variante = "") {
    const item = document.createElement("li");
    item.className = "campus__ligne";
    const textes = document.createElement("div");
    const nom = document.createElement("p");
    nom.className = "campus__ligne-titre";
    nom.textContent = titre;
    textes.append(nom);
    for (const texte of [detail].flat().filter(Boolean)) {
        const sous = document.createElement("p");
        sous.className = "texte-discret campus__ligne-detail";
        sous.textContent = texte;
        textes.append(sous);
    }
    item.append(textes);
    if (badge) {
        const etiquette = document.createElement("span");
        etiquette.className = `badge${variante ? ` badge--${variante}` : ""}`;
        etiquette.textContent = badge;
        item.append(etiquette);
    }
    return item;
}

function remplir(liste, vide, items) {
    liste.replaceChildren(...items);
    vide.hidden = items.length > 0;
}

/* ---------- Livreurs et missions ---------- */

function afficherVue(vue) {
    const livreurs = vue.drivers ?? [];
    const attente = vue.pending ?? [];
    elements.enLigne.textContent = livreurs.filter(l => l.driver.status === "AVAILABLE").length;
    elements.enLivraison.textContent = livreurs.reduce((total, l) => total + l.jobs.length, 0);
    elements.enAttente.textContent = attente.length;

    remplir(elements.listeLivreurs, elements.videLivreurs, livreurs.map(({ driver, jobs }) => ligne(
        driver.name,
        jobs.length ? jobs.map(job => `${trajet(job)} · ${STATUTS_MISSION[job.status] ?? job.status}`) : driver.position?.name ? `À ${driver.position.name}` : "",
        STATUTS_LIVREUR[driver.status] ?? driver.status,
        driver.status === "OFFLINE" ? "neutre" : "")));

    remplir(elements.listeAttente, elements.videAttente, attente.map(job => ligne(
        trajet(job),
        `${formaterPrix(job.price)} · avant ${formaterHeure(job.deadline)}`,
        "En attente", "neutre")));

    const cles = new Set();
    const points = [];
    for (const { driver, jobs } of livreurs) {
        const type = driver.status === "OFFLINE" ? "hors-ligne" : "livreur";
        plan.placer(`livreur-${driver.id}`, driver.position, driver.name, type);
        cles.add(`livreur-${driver.id}`);
        if (driver.status !== "OFFLINE") points.push(driver.position);
        for (const job of jobs) {
            plan.placer(`depot-${job.id}`, job.request.dropoff, job.request.dropoff?.name || "Client", "destination");
            plan.tracer(`trajet-${job.id}`, [driver.position, ...(job.status === "ACCEPTED" ? [job.request.pickup] : []), job.request.dropoff]);
            cles.add(`depot-${job.id}`);
            cles.add(`trajet-${job.id}`);
            points.push(job.request.pickup, job.request.dropoff);
        }
    }
    for (const job of attente) {
        plan.placer(`retrait-${job.id}`, job.request.pickup, `${job.request.pickup?.name || "Restaurant"} · en attente`);
        cles.add(`retrait-${job.id}`);
        points.push(job.request.pickup);
    }
    plan.garder(cles);
    plan.cadrer(points);
    plan.redimensionner();
}

/* ---------- Alertes et seuils ---------- */

function afficherAlertes(alertes) {
    const actives = alertes.filter(a => a.status === "ACTIVE");
    elements.alertes.textContent = actives.length;
    elements.tuileAlertes.classList.toggle("campus__chiffre--alerte", actives.length > 0);
    remplir(elements.listeAlertes, elements.videAlertes, alertes.slice(0, 8).map(alerte => ligne(
        TYPES_ALERTE[alerte.type] ?? alerte.type,
        [alerte.message, `${alerte.status === "ACTIVE" ? "Depuis" : "Résolue à"} ${formaterHeure(alerte.status === "ACTIVE" ? alerte.triggeredAt : alerte.resolvedAt ?? alerte.triggeredAt)}`],
        alerte.status === "ACTIVE" ? "Active" : "Résolue",
        alerte.status === "ACTIVE" ? "alerte" : "neutre")));
}

/* ---------- Bilan des commandes ---------- */

function afficherStatistiques(statistiques) {
    elements.commandes.textContent = statistiques.totalOrders;
    elements.echecs.textContent = statistiques.failedOrders;
    // le taux porte sur les dernières commandes de l'échantillon des seuils, comme l'alerte
    elements.tauxEchec.textContent = formaterPourcentage(statistiques.failureRate);
    const derniers = statistiques.sampledOrders ?? statistiques.totalOrders;
    elements.libelleTaux.textContent = derniers < statistiques.totalOrders
        ? `en échec sur les ${derniers} dernières` : "des commandes en échec";
}

function afficherSeuils(seuils) {
    elements.taux.value = Math.round(seuils.failureRateThreshold * 100);
    elements.echantillon.value = seuils.sampleSize;
    elements.aideRetard.textContent = `Une livraison est en retard important au-delà de ${seuils.majorDelayMinutes} min après l’heure demandée.`;
}

async function actualiser() {
    if (actualisationEnCours || document.hidden) return;
    actualisationEnCours = true;
    const version = versionSeuils;
    try {
        const [vue, alertes, statistiques] = await Promise.all([lireVueCampus(), listerAlertes(), lireStatistiques()]);
        afficherVue(vue);
        afficherAlertes(alertes);
        // bilan lu avant un changement de seuils : calculé sur l'ancien échantillon
        if (version === versionSeuils) afficherStatistiques(statistiques);
        elements.erreur.hidden = true;
        elements.miseAJour.textContent = `Mis à jour à ${new Date().toLocaleTimeString("fr-FR")}`;
    } catch (cause) {
        if (cause instanceof ErreurApi && cause.statut === 401) return;
        elements.texteErreur.textContent = message(cause);
        elements.erreur.hidden = false;
    } finally {
        actualisationEnCours = false;
    }
}

elements.formulaire.addEventListener("submit", async evenement => {
    evenement.preventDefault();
    elements.retour.textContent = "";
    try {
        afficherSeuils(await modifierSeuils(Number(elements.taux.value) / 100, Number(elements.echantillon.value)));
        elements.retour.textContent = "Seuils enregistrés. La part d’échecs est recalculée tout de suite ; les alertes, dès la prochaine livraison terminée.";
    } catch (cause) {
        elements.retour.textContent = message(cause);
        return;
    }
    // le COO calcule la part d'échecs avec les seuils en vigueur : on la relit sans attendre le prochain tour
    const version = ++versionSeuils;
    try {
        const statistiques = await lireStatistiques();
        if (version === versionSeuils) afficherStatistiques(statistiques);
    } catch {
        // le prochain tour d'actualisation réessaiera et affichera l'erreur
    }
});

lireSeuils().then(afficherSeuils).catch(cause => { elements.retour.textContent = message(cause); });
actualiser();
const minuterie = window.setInterval(actualiser, ACTUALISATION);
document.addEventListener("visibilitychange", () => {
    if (!document.hidden) actualiser();
});
window.addEventListener("pagehide", () => window.clearInterval(minuterie), { once: true });

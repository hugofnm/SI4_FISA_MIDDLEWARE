import { appelerApi } from "./client.js";

const PREFIXE = "/api/ps7";

export function demanderDevisLivraison(demande) {
    return appelerApi(`${PREFIXE}/quotes`, { methode: "POST", corps: demande });
}

export function accepterDevisLivraison(quoteId) {
    return appelerApi(`${PREFIXE}/quotes/${encodeURIComponent(quoteId)}/acceptance`, { methode: "POST" });
}

// la commande de la mission doit déjà être annulée côté COO
export function annulerMission(jobId) {
    return appelerApi(`${PREFIXE}/jobs/${encodeURIComponent(jobId)}/cancellation`, { methode: "POST" });
}

// tracé restaurant -> client (seulement pour le client de la commande)
export function lireTrajetLivraison(jobId) {
    return appelerApi(`${PREFIXE}/jobs/${encodeURIComponent(jobId)}/route`);
}

export function lireMission(jobId) {
    return appelerApi(`${PREFIXE}/jobs/${encodeURIComponent(jobId)}`);
}

export function lireSuiviLivraison(followId) {
    return appelerApi(`${PREFIXE}/tracking/${encodeURIComponent(followId)}`);
}

export function lireLivreur(driverId) {
    return appelerApi(`${PREFIXE}/drivers/${encodeURIComponent(driverId)}`);
}

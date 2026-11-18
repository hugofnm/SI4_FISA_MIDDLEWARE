import { appelerApi } from "./client.js";

// Services de livraison Polyveroo (PS7) : la passerelle traduit ces appels JSON en SOAP.
const PREFIXE = "/api/ps7";

// demande : { pickup, dropoff, itemCount, urgency } avec des positions { latitude, longitude, name }
// réponse : Quote { id, price, estimatedTime: "00:25:00", distance }
export function demanderDevisLivraison(demande) {
    return appelerApi(`${PREFIXE}/quotes`, { methode: "POST", corps: demande });
}

// crée la mission de livraison ; son id est le jobId à garder pour le suivi
export function accepterDevisLivraison(quoteId) {
    return appelerApi(`${PREFIXE}/quotes/${encodeURIComponent(quoteId)}/acceptance`, { methode: "POST" });
}

// DeliveryJob { id, status, deadline (UTC), request: { pickup, dropoff }, driverId, followId }
export function lireMission(jobId) {
    return appelerApi(`${PREFIXE}/jobs/${encodeURIComponent(jobId)}`);
}

// position du livreur et statut, une fois la mission acceptée
export function lireSuiviLivraison(followId) {
    return appelerApi(`${PREFIXE}/tracking/${encodeURIComponent(followId)}`);
}

export function lireLivreur(driverId) {
    return appelerApi(`${PREFIXE}/drivers/${encodeURIComponent(driverId)}`);
}

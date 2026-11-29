import { appelerApi } from "./client.js";

const PREFIXE = "/api/ps7/driver";

export function lireMoi() {
    return appelerApi(`${PREFIXE}/me`);
}

export function changerStatut(status) {
    return appelerApi(`${PREFIXE}/me/status`, { methode: "PUT", corps: { status } });
}

export function envoyerPosition(position) {
    return appelerApi(`${PREFIXE}/me/position`, { methode: "PUT", corps: position });
}

export function listerMissionsEnAttente() {
    return appelerApi(`${PREFIXE}/jobs/pending`);
}

export function listerMesMissions() {
    return appelerApi(`${PREFIXE}/jobs`);
}

export function lireDetailsMission(jobId) {
    return appelerApi(`${PREFIXE}/jobs/${encodeURIComponent(jobId)}`);
}

// tournée optimisée de toutes mes livraisons en cours
export function lireTournee() {
    return appelerApi(`${PREFIXE}/tour`);
}

export function accepterMission(jobId) {
    return appelerApi(`${PREFIXE}/jobs/${encodeURIComponent(jobId)}/acceptance`, { methode: "POST" });
}

function suivi(followId, suite) {
    return `${PREFIXE}/tracking/${encodeURIComponent(followId)}/${suite}`;
}

export function avancer(followId, position) {
    return appelerApi(suivi(followId, "position"), { methode: "POST", corps: position });
}

export function confirmerRecuperation(followId) {
    return appelerApi(suivi(followId, "pickup"), { methode: "POST" });
}

export function confirmerLivraison(followId) {
    return appelerApi(suivi(followId, "delivery"), { methode: "POST" });
}

// raison : CUSTOMER_UNAVAILABLE, DROPOFF_INACCESSIBLE ou DRIVER_UNABLE ; PS7 garde l'échec, le COO le relit
export function signalerEchec(followId, raison) {
    return appelerApi(suivi(followId, "failure"), { methode: "POST", corps: { reason: raison } });
}

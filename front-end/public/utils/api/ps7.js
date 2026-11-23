import { appelerApi } from "./client.js";

const PREFIXE = "/api/ps7";

export function demanderDevisLivraison(demande) {
    return appelerApi(`${PREFIXE}/quotes`, { methode: "POST", corps: demande });
}

// orderId : la passerelle renvoie ensuite les étapes du livreur au COO
export function accepterDevisLivraison(quoteId, orderId) {
    const requete = orderId ? `?orderId=${encodeURIComponent(orderId)}` : "";
    return appelerApi(`${PREFIXE}/quotes/${encodeURIComponent(quoteId)}/acceptance${requete}`, { methode: "POST" });
}

export function annulerMission(jobId, orderId) {
    return appelerApi(`${PREFIXE}/jobs/${encodeURIComponent(jobId)}/cancellation?orderId=${encodeURIComponent(orderId)}`,
        { methode: "POST" });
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

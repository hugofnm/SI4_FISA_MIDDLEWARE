import { appelerApi } from "./client.js";

export function lireVueCampus() {
    return appelerApi("/api/ps7/admin/overview");
}

export function listerAlertes() {
    return appelerApi("/api/coo/admin/alerts");
}

export function lireStatistiques() {
    return appelerApi("/api/coo/admin/monitoring/statistics");
}

export function lireSeuils() {
    return appelerApi("/api/coo/admin/monitoring/thresholds");
}

export function modifierSeuils(failureRateThreshold, sampleSize) {
    return appelerApi("/api/coo/admin/monitoring/thresholds", { methode: "PUT", corps: { failureRateThreshold, sampleSize } });
}

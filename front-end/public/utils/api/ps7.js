import { appelerApi } from "./client.js";

// devis, mission, suivi et annulation passent par le COO (utils/api/coo.js) : il ne reste ici que le tracé
// restaurant -> client affiché sur la page de suivi (seulement pour le client de la commande)
export function lireTrajetLivraison(jobId) {
    return appelerApi(`/api/ps7/jobs/${encodeURIComponent(jobId)}/route`);
}

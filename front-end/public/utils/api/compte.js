import { appelerApi, ErreurApi } from "./client.js";

let compte = null;

export function lireCompte() {
    compte ??= appelerApi("/api/me").catch(erreur => {
        compte = null;
        throw erreur;
    });
    return compte;
}

// null si pas connecté
export async function lireCompteSiConnecte() {
    try {
        return await appelerApi("/api/me", { connexionSi401: false });
    } catch (erreur) {
        if (erreur instanceof ErreurApi && erreur.statut === 401) {
            return null;
        }
        throw erreur;
    }
}

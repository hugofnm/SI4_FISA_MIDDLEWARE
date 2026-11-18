import { appelerApi, ErreurApi } from "./client.js";

// Compte de l'utilisateur connecté, donné par la passerelle : { id (COO), username, campusStatus, name, email, roles }.
let compte = null;

export function lireCompte() {
    compte ??= appelerApi("/api/me").catch(erreur => {
        compte = null;
        throw erreur;
    });
    return compte;
}

// Pour les pages qui s'affichent aussi sans connexion : null au lieu de partir sur Keycloak.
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

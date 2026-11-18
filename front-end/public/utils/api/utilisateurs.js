import { appelerApi, attendre, ErreurApi, MODE_EXEMPLE } from "./client.js";
import { UTILISATEURS } from "./donnees-exemple.js";

// Utilisateurs de l'API COO, via la passerelle.
const PREFIXE = "/api/coo";

// Retrouve un utilisateur COO par son nom (COO génère lui-même les identifiants).
export async function trouverUtilisateur(username) {
    const utilisateurs = MODE_EXEMPLE
        ? (await attendre(100), structuredClone(UTILISATEURS))
        : await appelerApi(`${PREFIXE}/users`);
    const utilisateur = utilisateurs.find(u => u.username === username);
    if (!utilisateur) {
        throw new ErreurApi(`Le compte « ${username} » n'existe pas.`, 404);
    }
    return utilisateur;
}

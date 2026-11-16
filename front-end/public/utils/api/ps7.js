import { appelerApi, attendre, MODE_EXEMPLE } from "./client.js";
import { COMMANDES, PROFIL } from "./donnees-exemple.js";
import { CLES, lire } from "../stockage.js";

const PREFIXE = "/api/ps7";

// Commandes de l'utilisateur connecté (identifié par la passerelle, pas de paramètre à passer).
export async function listerCommandes() {
    if (MODE_EXEMPLE) {
        await attendre(150);
        // Simule le backend : la commande validée sur la page Devis apparaît dans la liste.
        const commandeLocale = lire(CLES.commandeEnCours);
        return commandeLocale ? [commandeLocale, ...COMMANDES] : [...COMMANDES];
    }
    return appelerApi(`${PREFIXE}/commandes`);
}

// Profil de l'utilisateur connecté (nom, contact, adresse, préférences alimentaires).
export async function lireProfil() {
    if (MODE_EXEMPLE) {
        await attendre(150);
        return structuredClone(PROFIL);
    }
    return appelerApi(`${PREFIXE}/profil`);
}

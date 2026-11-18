import { appelerApi, attendre, MODE_EXEMPLE } from "./client.js";
import { PROFIL } from "./donnees-exemple.js";

const PREFIXE = "/api/ps7";

// Profil de l'utilisateur connecté (nom, contact, adresse, préférences alimentaires).
export async function lireProfil() {
    if (MODE_EXEMPLE) {
        await attendre(150);
        return structuredClone(PROFIL);
    }
    return appelerApi(`${PREFIXE}/profil`);
}

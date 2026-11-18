import { appelerApi, attendre, ErreurApi, MODE_EXEMPLE } from "./client.js";
import { PROFIL } from "./donnees-exemple.js";

const PREFIXE = "/api/ps7";
const DELAI_ACCEPTATION_EXEMPLE = 15_000;
const DEPART_EXEMPLE = { latitude: 48.8428, longitude: 2.3496, name: "La Tavola" };
const ARRIVEE_EXEMPLE = { latitude: 48.8483, longitude: 2.3448, name: "Chez vous" };
const TRACE_EXEMPLE = [
    [48.8428, 2.3496], [48.8440, 2.3492], [48.8440, 2.3478],
    [48.8455, 2.3478], [48.8455, 2.3461], [48.8470, 2.3461],
    [48.8470, 2.3448], [48.8483, 2.3448]
];

function dateValide(valeur, repli) {
    const date = new Date(valeur);
    return Number.isNaN(date.getTime()) ? repli : date;
}

function ajouterMinutes(date, minutes) {
    return new Date(date.getTime() + minutes * 60_000);
}

function missionExemple(commande, etatForce) {
    const maintenant = new Date();
    const creeLe = dateValide(commande?.creeLe, ajouterMinutes(maintenant, -18));
    const acceptee = etatForce === "accepte" || (etatForce !== "recherche"
        && (!commande || maintenant.getTime() - creeLe.getTime() >= DELAI_ACCEPTATION_EXEMPLE));
    const deadline = new Date(Math.max(ajouterMinutes(creeLe, 36).getTime(), ajouterMinutes(maintenant, 15).getTime()));
    const restaurantNom = commande?.restaurantNom || "La Tavola";

    return {
        id: commande?.jobId || commande?.id || "2841",
        numero: commande?.id || "2841",
        restaurantNom,
        statut: acceptee ? "ACCEPTED" : "PENDING",
        creeLe: creeLe.toISOString(),
        deadline: deadline.toISOString(),
        creneau: commande?.creneau ?? null,
        pickup: { ...DEPART_EXEMPLE, name: restaurantNom },
        dropoff: { ...ARRIVEE_EXEMPLE, name: commande?.adresse || "Chez vous" },
        followId: acceptee ? "exemple-suivi" : null,
        livreur: acceptee ? {
            id: "exemple-livreur",
            nom: "Tom",
            position: { latitude: 48.8446, longitude: 2.3481 }
        } : null,
        trace: acceptee ? TRACE_EXEMPLE : null,
        simulation: true
    };
}

/**
 * Contrat consommé par la page Suivi. Les URL HTTP ci-dessous sont provisoires :
 * la gateway devra les exposer et traduire les appels SOAP PS7 avant MODE_EXEMPLE=false.
 * Le devis réel devra enregistrer le jobId renvoyé par AcceptQuote.
 */
export async function lireSuiviCommande(commande, { etatForce = null } = {}) {
    if (MODE_EXEMPLE) {
        await attendre(150);
        return missionExemple(commande, etatForce);
    }

    if (!commande?.jobId) {
        throw new ErreurApi("Cette commande ne possède pas encore d’identifiant de mission PS7.", 0);
    }

    const mission = await appelerApi(`${PREFIXE}/jobs/${encodeURIComponent(commande.jobId)}`);
    let statut = mission.status;
    let livreur = null;
    if (mission.followId && mission.driverId && statut !== "PENDING") {
        const [suivi, conducteur] = await Promise.all([
            appelerApi(`${PREFIXE}/tracking/${encodeURIComponent(mission.followId)}`),
            appelerApi(`${PREFIXE}/drivers/${encodeURIComponent(mission.driverId)}`)
        ]);
        statut = suivi.status;
        livreur = { id: mission.driverId, nom: conducteur.name, position: suivi.position };
    }

    return {
        id: mission.id,
        numero: commande.id || mission.id,
        restaurantNom: commande.restaurantNom,
        statut,
        creeLe: commande.creeLe,
        deadline: mission.deadline,
        creneau: commande.creneau,
        pickup: mission.request?.pickup,
        dropoff: mission.request?.dropoff,
        followId: mission.followId,
        livreur,
        trace: null,
        simulation: false
    };
}

// Profil de l'utilisateur connecté (nom, contact, adresse, préférences alimentaires).
export async function lireProfil() {
    if (MODE_EXEMPLE) {
        await attendre(150);
        return structuredClone(PROFIL);
    }
    return appelerApi(`${PREFIXE}/profil`);
}

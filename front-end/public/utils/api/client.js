// Tous les appels passent par la passerelle (même origine) : le cookie de session part tout seul.
const CLE_REDIRECTION = "polymiam.redirection-connexion";

export class ErreurApi extends Error {
    constructor(message, statut) {
        super(message);
        this.name = "ErreurApi";
        this.statut = statut;
    }
}

export function adresseConnexion(retour = `${location.pathname}${location.search}`) {
    return `/auth/login?returnUrl=${encodeURIComponent(retour)}`;
}

// Session expirée ou absente : on part se connecter, sauf si on en revient à l'instant (évite une boucle).
function allerSeConnecter() {
    try {
        const derniere = Number(sessionStorage.getItem(CLE_REDIRECTION) ?? 0);
        if (Date.now() - derniere < 10_000) {
            return false;
        }
        sessionStorage.setItem(CLE_REDIRECTION, String(Date.now()));
    } catch {
    }
    location.assign(adresseConnexion());
    return true;
}

export async function appelerApi(chemin, { methode = "GET", corps, connexionSi401 = true } = {}) {
    let reponse;
    try {
        reponse = await fetch(chemin, {
            method: methode,
            headers: corps === undefined ? { Accept: "application/json" } : { Accept: "application/json", "Content-Type": "application/json" },
            body: corps === undefined ? undefined : JSON.stringify(corps)
        });
    } catch {
        throw new ErreurApi("Impossible de joindre le serveur. Vérifiez votre connexion puis réessayez.", 0);
    }

    const texte = await reponse.text();
    let donnees = null;
    if (texte) {
        try {
            donnees = JSON.parse(texte);
        } catch {
            donnees = null;
        }
    }

    if (reponse.status === 401 && connexionSi401 && allerSeConnecter()) {
        throw new ErreurApi("Redirection vers la page de connexion…", 401);
    }
    if (!reponse.ok) {
        const message = donnees?.message ?? donnees?.error ?? `Le service a répondu avec l'erreur ${reponse.status}.`;
        throw new ErreurApi(message, reponse.status);
    }
    return donnees;
}

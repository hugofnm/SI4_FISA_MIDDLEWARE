export const MODE_EXEMPLE = true;

export class ErreurApi extends Error {
    constructor(message, statut) {
        super(message);
        this.name = "ErreurApi";
        this.statut = statut;
    }
}

export async function appelerApi(chemin, { methode = "GET", corps } = {}) {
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

    if (!reponse.ok) {
        const message = donnees?.message ?? donnees?.error ?? `Le service a répondu avec l'erreur ${reponse.status}.`;
        throw new ErreurApi(message, reponse.status);
    }
    return donnees;
}

export function attendre(millisecondes) {
    return new Promise(resoudre => setTimeout(resoudre, millisecondes));
}

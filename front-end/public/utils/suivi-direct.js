// Suivi en direct par la passerelle : Server-Sent Events sur GET /api/suivi/{orderId}.
// Le navigateur ne parle plus au broker ActiveMQ : la passerelle vérifie la session et que la commande est à nous,
// s'abonne elle-même au topic de la livraison et ne transmet que ce que le client a le droit de voir
// (position du livreur seulement après la récupération du repas).
const RECONNEXION = 2_000;

export function ecouterSuivi(orderId, { connexion, position, etape, deconnexion }) {
    const url = `/api/suivi/${encodeURIComponent(orderId)}`;
    let source = null;
    let attente = null;
    let ferme = false;

    function lire(evenement) {
        try {
            return JSON.parse(evenement.data);
        } catch {
            return null;
        }
    }

    function ouvrir() {
        if (ferme) return;
        // même origine : le cookie de session est envoyé, aucun identifiant de broker côté navigateur
        source = new EventSource(url);
        source.addEventListener("pret", () => connexion?.());
        source.addEventListener("position", evenement => {
            const donnees = lire(evenement);
            if (donnees) position?.(donnees);
        });
        source.addEventListener("etape", evenement => {
            const donnees = lire(evenement);
            if (donnees?.statut) etape?.(donnees.statut);
        });
        source.addEventListener("error", () => {
            // EventSource ne se reconnecte pas après une erreur HTTP (session expirée, broker indisponible)
            // ni toujours après la fin du flux : on gère nous-mêmes la reconnexion.
            source.close();
            if (ferme) return;
            deconnexion?.();
            window.clearTimeout(attente);
            attente = window.setTimeout(ouvrir, RECONNEXION);
        });
    }

    ouvrir();
    return () => {
        ferme = true;
        window.clearTimeout(attente);
        source?.close();
    };
}

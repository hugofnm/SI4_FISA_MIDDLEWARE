// ActiveMQ Classic expose STOMP sur WebSocket (port 61614).
// Aucun identifiant de broker n'est nécessaire dans la configuration locale.
const RECONNEXION = 2_000;

export function ecouterSuivi(followId, { connexion, message, deconnexion }) {
    // Les cookies de session de localhost sont partagés entre ports et dépassent la limite d'en-têtes du broker (431).
    const hoteBroker = location.hostname === "localhost" ? "127.0.0.1"
        : location.hostname === "127.0.0.1" ? "localhost" : location.hostname;
    const url = `${location.protocol === "https:" ? "wss" : "ws"}://${hoteBroker}:61614/stomp`;
    const topic = `/topic/polyveroo.delivery.tracking.${followId}`;
    let socket = null;
    let attente = null;
    let ferme = false;
    let tampon = "";

    function envoyer(trame) {
        if (socket?.readyState === WebSocket.OPEN) socket.send(`${trame}\0`);
    }

    function recevoir(trame) {
        const debut = trame.indexOf("\n");
        if (debut < 0) return;
        const commande = trame.slice(0, debut).trim();
        if (commande === "CONNECTED") {
            envoyer(`SUBSCRIBE\nid:suivi\ndestination:${topic}\nack:auto\nreceipt:suivi-pret\n\n`);
        } else if (commande === "RECEIPT" && trame.includes("receipt-id:suivi-pret")) {
            connexion?.();
        } else if (commande === "MESSAGE") {
            const corps = trame.indexOf("\n\n");
            if (corps >= 0) {
                const entetes = Object.fromEntries(trame.slice(debut + 1, corps).split("\n")
                    .map(ligne => [ligne.slice(0, ligne.indexOf(":")), ligne.slice(ligne.indexOf(":") + 1)])
                    .filter(([nom]) => nom));
                message(trame.slice(corps + 2), entetes);
            }
        } else if (commande === "ERROR") {
            socket?.close();
        }
    }

    function ouvrir() {
        if (ferme) return;
        tampon = "";
        socket = new WebSocket(url, "stomp");
        socket.addEventListener("open", () => {
            envoyer(`CONNECT\naccept-version:1.2,1.1,1.0\nhost:${hoteBroker}\nheart-beat:0,0\n\n`);
        });
        socket.addEventListener("message", evenement => {
            tampon += evenement.data;
            let fin;
            while ((fin = tampon.indexOf("\0")) >= 0) {
                recevoir(tampon.slice(0, fin).replace(/^\n+/, ""));
                tampon = tampon.slice(fin + 1);
            }
        });
        socket.addEventListener("close", () => {
            if (ferme) return;
            deconnexion?.();
            attente = window.setTimeout(ouvrir, RECONNEXION);
        });
        socket.addEventListener("error", () => socket.close());
    }

    ouvrir();
    return () => {
        ferme = true;
        window.clearTimeout(attente);
        if (socket?.readyState === WebSocket.OPEN) envoyer("DISCONNECT\nreceipt:fin\n\n");
        socket?.close();
    };
}

import { ErreurApi } from "/utils/api/client.js";
import { lireCompteSiConnecte } from "/utils/api/compte.js";
import { PAGES } from "/utils/site.js";

const chargement = document.getElementById("connexion-chargement");
const zoneDeconnecte = document.getElementById("zone-deconnecte");
const zoneConnecte = document.getElementById("zone-connecte");
const erreurConnexion = document.getElementById("erreur-connexion");

// renvoyés par la passerelle quand la connexion Keycloak n'a pas abouti
const ERREURS = {
    connexion: "La connexion a été annulée ou refusée. Réessayez.",
    keycloak: "Le service de connexion est indisponible pour le moment. Réessayez dans quelques instants."
};

// Page demandée avant la connexion (?retour=/pages/profil/), limitée à notre site.
function adresseDeRetour() {
    const retour = new URLSearchParams(location.search).get("retour");
    if (retour) {
        try {
            const adresse = new URL(retour, location.origin);
            if (adresse.origin === location.origin) {
                return `${adresse.pathname}${adresse.search}${adresse.hash}`;
            }
        } catch {
        }
    }
    return PAGES.commandes;
}

function afficherErreur(texte) {
    erreurConnexion.textContent = texte;
    erreurConnexion.hidden = !texte;
}

async function afficherEtat() {
    const retour = encodeURIComponent(adresseDeRetour());
    document.getElementById("lien-connexion").href = `/auth/login?returnUrl=${retour}`;
    document.getElementById("lien-inscription").href = `/auth/register?returnUrl=${retour}`;
    document.getElementById("lien-continuer").href = adresseDeRetour();

    let compte = null;
    try {
        compte = await lireCompteSiConnecte();
    } catch (erreur) {
        afficherErreur(erreur instanceof ErreurApi ? erreur.message : "Une erreur inattendue est survenue.");
    }

    chargement.hidden = true;
    zoneDeconnecte.hidden = Boolean(compte);
    zoneConnecte.hidden = !compte;
    if (compte) {
        document.getElementById("nom-utilisateur").textContent = compte.name || compte.username;
    } else {
        const erreur = new URLSearchParams(location.search).get("erreur");
        if (ERREURS[erreur]) {
            afficherErreur(ERREURS[erreur]);
        }
    }
}

afficherEtat();

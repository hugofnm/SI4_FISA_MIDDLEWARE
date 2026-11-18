import { NOM_COMPTE_TEST } from "/pages/connexion/compte-test.js";
import { ErreurApi } from "/utils/api/client.js";
import { trouverUtilisateur } from "/utils/api/utilisateurs.js";
import { PAGES } from "/utils/site.js";
import { CLES, ecrire, lire, supprimer } from "/utils/stockage.js";

const zoneDeconnecte = document.getElementById("zone-deconnecte");
const zoneConnecte = document.getElementById("zone-connecte");
const boutonConnexion = document.getElementById("bouton-connexion");
const erreurConnexion = document.getElementById("erreur-connexion");
const message = document.getElementById("message-connexion");

document.getElementById("nom-compte-test").textContent = NOM_COMPTE_TEST;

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

function afficherEtat() {
    const utilisateur = lire(CLES.utilisateur);
    zoneDeconnecte.hidden = Boolean(utilisateur);
    zoneConnecte.hidden = !utilisateur;
    if (utilisateur) {
        document.getElementById("nom-utilisateur").textContent = utilisateur.username ?? "utilisateur";
        document.getElementById("lien-continuer").href = adresseDeRetour();
    }
}

boutonConnexion.addEventListener("click", async () => {
    afficherErreur("");
    boutonConnexion.disabled = true;
    boutonConnexion.textContent = "Connexion…";
    let connecte = false;
    try {
        // On garde ce que COO renvoie : { id, username, campusStatus }
        const utilisateur = await trouverUtilisateur(NOM_COMPTE_TEST);
        if (!ecrire(CLES.utilisateur, utilisateur)) {
            afficherErreur("Impossible d'enregistrer la connexion sur cet appareil.");
            return;
        }
        connecte = true;
        location.assign(adresseDeRetour());
    } catch (erreur) {
        afficherErreur(erreur instanceof ErreurApi ? erreur.message : "Une erreur inattendue est survenue.");
    } finally {
        if (!connecte) {
            boutonConnexion.disabled = false;
            boutonConnexion.textContent = "Se connecter";
        }
    }
});

document.getElementById("bouton-deconnexion").addEventListener("click", () => {
    supprimer(CLES.utilisateur);
    afficherEtat();
    message.textContent = "Vous êtes déconnecté.";
    boutonConnexion.focus();
});

afficherEtat();

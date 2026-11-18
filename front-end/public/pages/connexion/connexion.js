import { utilisateurDeTest } from "/pages/connexion/compte-test.js";
import { PAGES } from "/utils/site.js";
import { CLES, ecrire, lire, supprimer } from "/utils/stockage.js";

const zoneDeconnecte = document.getElementById("zone-deconnecte");
const zoneConnecte = document.getElementById("zone-connecte");
const message = document.getElementById("message-connexion");

document.getElementById("nom-compte-test").textContent = utilisateurDeTest().username;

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

function afficherEtat() {
    const utilisateur = lire(CLES.utilisateur);
    zoneDeconnecte.hidden = Boolean(utilisateur);
    zoneConnecte.hidden = !utilisateur;
    if (utilisateur) {
        document.getElementById("nom-utilisateur").textContent = utilisateur.username ?? "utilisateur";
        document.getElementById("lien-continuer").href = adresseDeRetour();
    }
}

document.getElementById("bouton-connexion").addEventListener("click", () => {
    if (!ecrire(CLES.utilisateur, utilisateurDeTest())) {
        message.textContent = "Impossible d'enregistrer la connexion sur cet appareil.";
        return;
    }
    location.assign(adresseDeRetour());
});

document.getElementById("bouton-deconnexion").addEventListener("click", () => {
    supprimer(CLES.utilisateur);
    afficherEtat();
    message.textContent = "Vous êtes déconnecté.";
    document.getElementById("bouton-connexion").focus();
});

afficherEtat();

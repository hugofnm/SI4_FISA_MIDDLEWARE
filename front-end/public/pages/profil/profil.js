import { ErreurApi } from "/utils/api/client.js";
import { lireCompte } from "/utils/api/compte.js";
import { STATUTS_CAMPUS } from "/utils/libelles.js";
import { LIEUX_LIVRAISON, lieuParId } from "/utils/lieux.js";
import { choisirLieuPrefere, CLES, lire } from "/utils/stockage.js";

const chargement = document.getElementById("profil-chargement");
const erreur = document.getElementById("profil-erreur");
const contenu = document.getElementById("profil-contenu");
const message = document.getElementById("profil-message");
const choixLieu = document.getElementById("profil-lieu");

function remplir(id, texte) {
    document.getElementById(id).textContent = texte || "Non renseigné";
}

// le compte vient de Keycloak (nom, e-mail) et du COO (statut sur le campus)
function afficherProfil(compte) {
    remplir("profil-nom", compte.name);
    remplir("profil-utilisateur", compte.username);
    remplir("profil-email", compte.email);
    remplir("profil-statut", STATUTS_CAMPUS[compte.campusStatus] ?? compte.campusStatus);
}

function afficherLieux() {
    const choisi = lieuParId(lire(CLES.lieu)).id;
    choixLieu.replaceChildren(...LIEUX_LIVRAISON.map(lieu => {
        const option = new Option(`${lieu.titre} · ${lieu.adresse}`, lieu.id);
        option.selected = lieu.id === choisi;
        return option;
    }));
}

async function chargerProfil() {
    chargement.hidden = false;
    erreur.hidden = true;
    contenu.hidden = true;
    try {
        afficherProfil(await lireCompte());
        contenu.hidden = false;
    } catch (cause) {
        document.getElementById("profil-erreur-texte").textContent =
            cause instanceof ErreurApi ? cause.message : "Une erreur inattendue est survenue.";
        erreur.hidden = false;
    } finally {
        chargement.hidden = true;
    }
}

choixLieu.addEventListener("change", () => {
    choisirLieuPrefere(choixLieu.value);
    message.textContent = `Lieu de livraison enregistré : ${lieuParId(choixLieu.value).titre}.`;
});

document.getElementById("profil-reessayer").addEventListener("click", chargerProfil);

afficherLieux();
chargerProfil();

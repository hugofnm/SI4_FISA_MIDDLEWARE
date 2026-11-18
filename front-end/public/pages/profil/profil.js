import { lireProfil } from "/utils/api/ps7.js";
import { ErreurApi } from "/utils/api/client.js";

const chargement = document.getElementById("profil-chargement");
const erreur = document.getElementById("profil-erreur");
const contenu = document.getElementById("profil-contenu");
const message = document.getElementById("profil-message");

function remplir(id, texte) {
    document.getElementById(id).textContent = texte || "Non renseigné";
}

function afficherProfil(profil) {
    remplir("profil-nom", profil.nom);
    remplir("profil-email", profil.email);
    remplir("profil-telephone", profil.telephone);
    remplir("profil-adresse", [profil.libelleAdresse, profil.adresse].filter(Boolean).join(" · "));

    const liste = document.getElementById("profil-preferences");
    const preferences = profil.preferences ?? [];
    if (preferences.length === 0) {
        const vide = document.createElement("li");
        vide.className = "texte-discret";
        vide.textContent = "Aucune préférence enregistrée";
        liste.replaceChildren(vide);
    } else {
        liste.replaceChildren(...preferences.map(preference => {
            const item = document.createElement("li");
            item.className = "badge";
            item.textContent = preference;
            return item;
        }));
    }
}

async function chargerProfil() {
    chargement.hidden = false;
    erreur.hidden = true;
    contenu.hidden = true;
    try {
        afficherProfil(await lireProfil());
        contenu.hidden = false;
    } catch (cause) {
        document.getElementById("profil-erreur-texte").textContent =
            cause instanceof ErreurApi ? cause.message : "Une erreur inattendue est survenue.";
        erreur.hidden = false;
    } finally {
        chargement.hidden = true;
    }
}

document.getElementById("profil-reessayer").addEventListener("click", chargerProfil);

// Modifier, gérer les adresses et se déconnecter : pas encore d'écran ni de passerelle de sécurité.
for (const bouton of document.querySelectorAll("[data-indisponible]")) {
    bouton.addEventListener("click", () => {
        message.textContent = `« ${bouton.textContent.replace("→", "").trim()} » n'est pas encore disponible.`;
    });
}

chargerProfil();

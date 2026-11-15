import { ouvrirModale } from "../../components/modale/modale.js";
import { formaterPrix } from "../../utils/format.js";
import { ajouterAuPanier, totalPanier } from "../../utils/stockage.js";
import { CARTES, RESTAURANTS } from "../../utils/api/donnees-exemple.js";

const COULEURS = [
    ["--couleur-fond", "Fond des pages"],
    ["--couleur-surface", "Cartes et en-tête"],
    ["--couleur-texte", "Texte principal"],
    ["--couleur-texte-discret", "Texte discret"],
    ["--couleur-vert", "Actions principales"],
    ["--couleur-vert-clair", "Encadrés verts"],
    ["--couleur-champ", "Champs"],
    ["--couleur-bordure", "Bordures"],
    ["--couleur-danger", "Annulation"]
];

const styles = getComputedStyle(document.documentElement);
const nuancier = document.getElementById("nuancier");
for (const [variable, usage] of COULEURS) {
    const item = document.createElement("li");
    item.className = "guide__couleur";
    const echantillon = document.createElement("span");
    echantillon.className = "guide__echantillon";
    echantillon.style.background = `var(${variable})`;
    const nom = document.createElement("strong");
    nom.textContent = usage;
    const valeur = document.createElement("code");
    valeur.textContent = `${variable} · ${styles.getPropertyValue(variable).trim()}`;
    item.append(echantillon, nom, valeur);
    nuancier.append(item);
}

const FRAIS_LIVRAISON = 2.9;

function afficherPrix() {
    const repas = totalPanier();
    document.getElementById("prix-repas").textContent = formaterPrix(repas);
    document.getElementById("prix-livraison").textContent = formaterPrix(FRAIS_LIVRAISON);
    document.getElementById("prix-total").textContent = formaterPrix(repas + FRAIS_LIVRAISON);
}

document.getElementById("ajouter-panier").addEventListener("click", () => {
    ajouterAuPanier(RESTAURANTS[0], CARTES[RESTAURANTS[0].id][0]);
    afficherPrix();
});

document.querySelectorAll(".puce").forEach(puce => {
    puce.addEventListener("click", () => {
        document.querySelectorAll(".puce").forEach(autre => autre.setAttribute("aria-pressed", String(autre === puce)));
    });
});

document.getElementById("ouvrir-modale").addEventListener("click", async () => {
    const choix = await ouvrirModale(document.getElementById("modale-exemple"));
    document.getElementById("resultat-modale").textContent = `Choix dans la modale : ${choix}.`;
});

afficherPrix();

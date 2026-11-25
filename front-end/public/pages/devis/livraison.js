// carte du lieu de livraison et choix d'une heure plus tard, pour la page devis

import { Plan } from "/components/plan/plan.js";
import { formaterHeure } from "/utils/format.js";
import { LIEUX_LIVRAISON } from "/utils/lieux.js";

// le COO propose une heure toutes les 15 min ; au-delà on propose 3 h de plus, le même jour
const PAS_MINUTES = 15;
const NOMBRE_PLUS_TARD = 12;

function element(balise, classe, texte) {
    const noeud = document.createElement(balise);
    if (classe) noeud.className = classe;
    if (texte !== undefined) noeud.textContent = texte;
    return noeud;
}

/* ---------- Carte des lieux de livraison ---------- */

// renvoie la fonction qui met en avant le lieu choisi
export function creerCarteLieux(canvas, secours) {
    const plan = new Plan(canvas, secours);
    return lieu => {
        for (const autre of LIEUX_LIVRAISON) {
            plan.placer(autre.id, autre.position, autre.titre, autre.id === lieu.id ? "destination" : "hors-ligne");
        }
        // cadre une seule fois sur les trois entrées, dès que la carte est visible
        plan.cadrer(LIEUX_LIVRAISON.map(autre => autre.position));
        canvas.setAttribute("aria-label", `Plan du campus, lieu de livraison choisi : ${lieu.titre}, ${lieu.adresse}`);
    };
}

/* ---------- Heure plus tard ---------- */

// même format que le COO (LocalDateTime sans fuseau)
function enTexte(date) {
    const deux = nombre => String(nombre).padStart(2, "0");
    return `${date.getFullYear()}-${deux(date.getMonth() + 1)}-${deux(date.getDate())}`
        + `T${deux(date.getHours())}:${deux(date.getMinutes())}:00`;
}

export function heuresPlusTard(heures) {
    if (heures.length === 0) return [];
    const derniere = new Date(heures.at(-1));
    const suivantes = [];
    for (let rang = 1; rang <= NOMBRE_PLUS_TARD; rang++) {
        const heure = new Date(derniere.getTime() + rang * PAS_MINUTES * 60_000);
        if (heure.toDateString() !== derniere.toDateString()) break;
        suivantes.push(enTexte(heure));
    }
    return suivantes;
}

// tuile « + Plus tard » : l'heure prise dans le menu devient une tuile cochée comme les autres
export function creerChoixPlusTard(heures, creerHeure) {
    const suivantes = heuresPlusTard(heures);
    if (suivantes.length === 0) return null;

    const tuile = element("div", "devis-heure devis-heure--plus-tard");
    const signe = element("span", "devis-heure__signe", "+");
    signe.setAttribute("aria-hidden", "true");
    const texte = element("span");
    texte.append(element("strong", "", "Plus tard"), element("small", "", "Autre heure"));

    const menu = element("select", "devis-heure__menu");
    menu.setAttribute("aria-label", "Choisir une heure de livraison plus tard");
    const invite = new Option("Plus tard", "", true, true);
    invite.disabled = true;
    menu.append(invite, ...suivantes.map(heure => new Option(formaterHeure(heure), heure)));

    // l'événement remonte ensuite à la liste des heures, qui recalcule le prix avec la nouvelle tuile cochée
    menu.addEventListener("change", () => {
        const choisie = creerHeure(menu.value, true);
        choisie.classList.add("devis-heure--ajoutee");
        tuile.parentElement.querySelector(".devis-heure--ajoutee")?.remove();
        tuile.before(choisie);
        menu.selectedIndex = 0;
    });

    tuile.append(signe, texte, menu);
    return tuile;
}

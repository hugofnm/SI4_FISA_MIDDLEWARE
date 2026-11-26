import { ouvrirModale } from "/components/modale/modale.js";
import { ErreurApi } from "/utils/api/client.js";
import { lireCarte, lireRestaurant, photoPlat, photoRestaurant } from "/utils/api/coo.js";
import { formaterPrix } from "/utils/format.js";
import { CATEGORIES, GAMMES_DE_PRIX } from "/utils/libelles.js";
import { NOM_SITE, PAGES } from "/utils/site.js";
import { ajouterAuPanier, EVENEMENT_PANIER, lirePanier, totalPanier } from "/utils/stockage.js";

const QUANTITE_MAX = 20;

const bandeau = document.getElementById("bandeau-restaurant");
const titre = document.getElementById("nom-restaurant");
const infos = document.getElementById("infos-restaurant");
const photo = document.getElementById("photo-restaurant");
const corps = document.getElementById("corps-restaurant");
const filtres = document.getElementById("filtres-carte");
const zoneCarte = document.getElementById("zone-carte");
const message = document.getElementById("message-page");
const modelePlat = document.getElementById("modele-plat");

const panierNom = document.getElementById("panier-nom");
const panierContenu = document.getElementById("panier-contenu");
const lienPanier = document.getElementById("lien-panier");

const modalePlat = document.getElementById("modale-plat");
const blocSupplements = document.getElementById("bloc-supplements");
const optionsPlat = document.getElementById("options-plat");
const valeurQuantite = document.getElementById("quantite-plat");
const boutonMoins = document.getElementById("quantite-moins");
const boutonPlus = document.getElementById("quantite-plus");
const boutonAjouterPlat = document.getElementById("bouton-ajouter-plat");
const modaleRemplacer = document.getElementById("modale-remplacer");

const adresse = new URL(location.href);
const restaurantId = (adresse.searchParams.get("id") ?? "").trim();
let categorieActive = adresse.searchParams.get("categorie") ?? "tout";

let restaurant = null;
let plats = [];
let platOuvert = null;
let quantite = 1;

document.getElementById("lien-retour").href = PAGES.accueil;
lienPanier.href = PAGES.panier;

function element(balise, classe, texte) {
    const noeud = document.createElement(balise);
    if (classe) noeud.className = classe;
    if (texte !== undefined) noeud.textContent = texte;
    return noeud;
}

function arrondir(montant) {
    return Math.round(montant * 100) / 100;
}

// Bandeau

function afficherRestaurant() {
    titre.textContent = restaurant.name;
    document.title = `${restaurant.name} – ${NOM_SITE}`;

    const morceaux = [];
    for (const info of [restaurant.cuisineType, restaurant.restaurantType, restaurant.pickupLocation, GAMMES_DE_PRIX[restaurant.priceRange]]) {
        if (info) {
            morceaux.push(element("li", "", info));
        }
    }
    infos.replaceChildren(...morceaux);

    if (restaurant.imageUrl) {
        photo.src = photoRestaurant(restaurant.id);
        photo.hidden = false;
        bandeau.classList.add("bandeau-restaurant--photo");
    }
}

// Filtres par catégorie

function categoriesPresentes() {
    const connues = Object.keys(CATEGORIES).filter(categorie => plats.some(plat => plat.category === categorie));
    const autres = [...new Set(plats.map(plat => plat.category))].filter(categorie => categorie && !connues.includes(categorie));
    return [...connues, ...autres];
}

function mettreAJourAdresse() {
    const nouvelle = new URL(location.href);
    if (categorieActive === "tout") {
        nouvelle.searchParams.delete("categorie");
    } else {
        nouvelle.searchParams.set("categorie", categorieActive);
    }
    history.replaceState(null, "", nouvelle);
}

function afficherFiltres() {
    const categories = categoriesPresentes();
    if (!categories.includes(categorieActive)) {
        categorieActive = "tout";
    }
    // Un seul type de plat : les filtres ne servent à rien.
    if (categories.length < 2) {
        filtres.hidden = true;
        return;
    }

    const choix = [["tout", "Tout voir"], ...categories.map(categorie => [categorie, CATEGORIES[categorie] ?? categorie])];
    filtres.replaceChildren(...choix.map(([valeur, libelle]) => {
        const puce = element("button", "puce", libelle);
        puce.type = "button";
        puce.dataset.categorie = valeur;
        puce.setAttribute("aria-pressed", String(valeur === categorieActive));
        puce.addEventListener("click", () => {
            if (valeur === categorieActive) return;
            categorieActive = valeur;
            for (const autre of filtres.children) {
                autre.setAttribute("aria-pressed", String(autre.dataset.categorie === categorieActive));
            }
            mettreAJourAdresse();
            afficherPlats();
            const nombre = platsAffiches().length;
            message.textContent = `${libelle} : ${nombre} plat${nombre > 1 ? "s" : ""}.`;
        });
        return puce;
    }));
    filtres.hidden = false;
}

// Liste des plats

function platsAffiches() {
    return categorieActive === "tout" ? plats : plats.filter(plat => plat.category === categorieActive);
}

function creerCartePlat(plat) {
    const carte = modelePlat.content.firstElementChild.cloneNode(true);

    const details = carte.querySelector(".carte-plat__details");
    details.textContent = plat.name;
    details.addEventListener("click", () => ouvrirPlat(plat));

    const description = carte.querySelector(".carte-plat__description");
    if (plat.description) {
        description.textContent = plat.description;
    } else {
        description.remove();
    }

    carte.querySelector(".carte-plat__prix").textContent = formaterPrix(plat.price);

    const photoCarte = carte.querySelector(".carte-plat__photo");
    if (plat.imageUrl) {
        photoCarte.src = photoPlat(plat.id);
    } else {
        photoCarte.remove();
    }

    const ajouter = carte.querySelector(".carte-plat__ajouter");
    ajouter.setAttribute("aria-label", `Ajouter ${plat.name} au panier`);
    ajouter.addEventListener("click", () => ajouterAuPanierDepuisPage(plat, 1, []));
    return carte;
}

function afficherMessageCarte(texte, action) {
    const bloc = element("div", "carte menu-restaurant__message");
    bloc.append(element("p", "", texte));
    if (action) {
        const bouton = element("button", "bouton bouton--secondaire", action.libelle);
        bouton.type = "button";
        bouton.addEventListener("click", action.auClic);
        bloc.append(bouton);
    }
    zoneCarte.replaceChildren(bloc);
}

// Regroupe les plats par type, dans l'ordre d'un repas (entrées, plats, desserts, boissons).
// Les plats sans catégorie finissent dans « Autres ».
function groupesDePlats(liste) {
    const groupes = categoriesPresentes()
        .map(categorie => ({
            libelle: CATEGORIES[categorie] ?? categorie,
            plats: liste.filter(plat => plat.category === categorie)
        }));
    const sansCategorie = liste.filter(plat => !plat.category);
    groupes.push({ libelle: "Autres", plats: sansCategorie });
    return groupes.filter(groupe => groupe.plats.length > 0);
}

function creerSectionCategorie(groupe, index) {
    const section = element("section", "categorie-carte");
    const idTitre = `titre-categorie-${index}`;
    section.setAttribute("aria-labelledby", idTitre);

    const titreCategorie = element("h3", "categorie-carte__titre", groupe.libelle);
    titreCategorie.id = idTitre;

    const ul = element("ul", "liste-plats");
    ul.setAttribute("role", "list");
    ul.append(...groupe.plats.map(creerCartePlat));

    section.append(titreCategorie, ul);
    return section;
}

function afficherPlats() {
    const liste = platsAffiches();
    if (liste.length === 0) {
        afficherMessageCarte("Ce restaurant n'a pas encore publié sa carte.");
        return;
    }
    zoneCarte.replaceChildren(...groupesDePlats(liste).map(creerSectionCategorie));
}

// Panier contextuel

function afficherPanier() {
    const panier = lirePanier();
    const estVide = panier.lignes.length === 0;
    panierNom.hidden = estVide;
    lienPanier.hidden = estVide;

    if (estVide) {
        panierContenu.replaceChildren(element("p", "texte-discret",
            "Votre panier est vide. Ajoutez un plat avec le bouton +."));
        return;
    }

    panierNom.textContent = panier.restaurantNom;
    const contenu = [element("hr", "carte__separateur")];

    const lignes = element("ul", "panier-restaurant__lignes");
    lignes.setAttribute("role", "list");
    for (const ligne of panier.lignes) {
        const item = element("li", "carte__ligne");
        item.append(element("span", "panier-restaurant__article", `${ligne.quantity} × ${ligne.name}`),
            element("span", "panier-restaurant__prix", formaterPrix(ligne.unitPrice * ligne.quantity)));
        lignes.append(item);
    }
    contenu.push(lignes, element("hr", "carte__separateur"));

    const sousTotal = element("p", "carte__ligne");
    sousTotal.append(element("span", "", "Sous-total"), element("strong", "", formaterPrix(totalPanier(panier))));
    contenu.push(sousTotal);

    if (restaurant && panier.restaurantId !== restaurant.id) {
        contenu.push(element("p", "panier-restaurant__avertissement",
            `Ce panier vient de ${panier.restaurantNom}. Ajouter un plat de ${restaurant.name} le remplacera.`));
    }
    panierContenu.replaceChildren(...contenu);
}

// Ajout au panier

// Un plat avec suppléments devient une ligne à part dans le panier (id et prix différents).
function articlePourPanier(plat, supplements) {
    if (supplements.length === 0) {
        return plat;
    }
    return {
        id: [plat.id, ...supplements.map(supplement => supplement.id)].join("+"),
        name: `${plat.name} (${supplements.map(supplement => supplement.name).join(", ")})`,
        price: arrondir(plat.price + supplements.reduce((total, supplement) => total + supplement.price, 0))
    };
}

// Le panier ne garde qu'un restaurant : on demande avant de vider celui d'un autre restaurant.
async function ajouterAuPanierDepuisPage(plat, nombre, supplements) {
    const panier = lirePanier();
    if (panier.lignes.length > 0 && panier.restaurantId !== restaurant.id) {
        document.getElementById("texte-remplacer").textContent =
            `Votre panier contient des plats de ${panier.restaurantNom}. Pour ajouter ce plat de ${restaurant.name}, il sera vidé.`;
        const choix = await ouvrirModale(modaleRemplacer);
        if (choix !== "remplacer") {
            message.textContent = "Votre panier n'a pas été modifié.";
            return;
        }
    }

    const article = articlePourPanier(plat, supplements);
    ajouterAuPanier(restaurant, article, nombre);
    message.textContent = `${nombre} × ${article.name} ajouté${nombre > 1 ? "s" : ""} au panier.`;
}

// Modale d'un plat

function supplementsChoisis() {
    const supplements = platOuvert?.supplements ?? [];
    const coches = [...optionsPlat.querySelectorAll("input:checked")].map(saisie => saisie.value);
    return supplements.filter(supplement => coches.includes(supplement.id));
}

function mettreAJourModale() {
    valeurQuantite.textContent = String(quantite);
    boutonMoins.disabled = quantite <= 1;
    boutonPlus.disabled = quantite >= QUANTITE_MAX;
    const prixUnitaire = articlePourPanier(platOuvert, supplementsChoisis()).price;
    boutonAjouterPlat.textContent = `Ajouter au panier · ${formaterPrix(prixUnitaire * quantite)}`;
}

function creerOption(supplement) {
    const option = element("label", "option-plat");
    const saisie = element("input");
    saisie.type = "checkbox";
    saisie.name = "supplement";
    saisie.value = supplement.id;
    option.append(saisie, element("span", "", supplement.name), element("span", "", `+${formaterPrix(supplement.price)}`));
    return option;
}

async function ouvrirPlat(plat) {
    platOuvert = plat;
    quantite = 1;

    const photoModale = document.getElementById("photo-plat");
    photoModale.hidden = !plat.imageUrl;
    if (plat.imageUrl) {
        photoModale.src = photoPlat(plat.id);
    }

    document.getElementById("titre-plat").textContent = plat.name;
    document.getElementById("prix-plat").textContent = formaterPrix(plat.price);
    const description = document.getElementById("description-plat");
    description.textContent = plat.description ?? "";
    description.hidden = !plat.description;

    const supplements = Array.isArray(plat.supplements) ? plat.supplements : [];
    optionsPlat.replaceChildren(...supplements.map(creerOption));
    blocSupplements.hidden = supplements.length === 0;
    mettreAJourModale();

    const choix = await ouvrirModale(modalePlat);
    if (choix === "ajouter") {
        await ajouterAuPanierDepuisPage(plat, quantite, supplementsChoisis());
    }
}

boutonMoins.addEventListener("click", () => {
    quantite = Math.max(1, quantite - 1);
    mettreAJourModale();
});

boutonPlus.addEventListener("click", () => {
    quantite = Math.min(QUANTITE_MAX, quantite + 1);
    mettreAJourModale();
});

optionsPlat.addEventListener("change", mettreAJourModale);

// Chargement

function afficherErreur(titrePage, texte, action) {
    titre.textContent = titrePage;
    document.title = `${titrePage} – ${NOM_SITE}`;
    infos.replaceChildren();

    const bloc = element("div", "carte menu-restaurant__message");
    bloc.append(element("p", "", texte));
    bloc.append(action);
    corps.replaceChildren(bloc);
}

function lienVersAccueil() {
    const lien = element("a", "bouton bouton--principal", "Voir tous les restaurants");
    lien.href = PAGES.accueil;
    return lien;
}

async function chargerPage() {
    if (!restaurantId) {
        afficherErreur("Restaurant introuvable", "Aucun restaurant n'a été choisi.", lienVersAccueil());
        return;
    }

    zoneCarte.setAttribute("aria-busy", "true");
    try {
        const [restaurantCharge, carte] = await Promise.all([lireRestaurant(restaurantId), lireCarte(restaurantId)]);
        restaurant = restaurantCharge;
        plats = Array.isArray(carte) ? carte : [];
        afficherRestaurant();
        afficherFiltres();
        afficherPlats();
        afficherPanier();
    } catch (erreur) {
        if (erreur instanceof ErreurApi && erreur.statut === 404) {
            afficherErreur("Restaurant introuvable", erreur.message, lienVersAccueil());
        } else {
            const texte = erreur instanceof ErreurApi ? erreur.message : "Une erreur inattendue est survenue.";
            titre.textContent = "Restaurant indisponible";
            afficherMessageCarte(texte, { libelle: "Réessayer", auClic: chargerPage });
        }
    } finally {
        zoneCarte.removeAttribute("aria-busy");
    }
}

window.addEventListener(EVENEMENT_PANIER, afficherPanier);
afficherPanier();
chargerPage();

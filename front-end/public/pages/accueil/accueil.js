import { listerRestaurants, photoRestaurant } from "/utils/api/coo.js";
import { ErreurApi } from "/utils/api/client.js";
import { GAMMES_DE_PRIX } from "/utils/libelles.js";
import { NOM_SITE, PAGES } from "/utils/site.js";

const puces = [...document.querySelectorAll(".puce[data-filtre]")];
const zone = document.getElementById("zone-restaurants");
const titre = document.getElementById("titre-restaurants");
const messageResultats = document.getElementById("message-resultats");
const modele = document.getElementById("modele-restaurant");

const adresse = new URL(location.href);
const recherche = (adresse.searchParams.get("q") ?? "").trim();
let filtreActif = adresse.searchParams.get("filtre") ?? "tout";
if (!puces.some(puce => puce.dataset.filtre === filtreActif)) {
    filtreActif = "tout";
}

// Sert à ignorer la réponse d'un ancien chargement si l'utilisateur a changé de filtre entre-temps.
let numeroChargement = 0;

function puceActive() {
    return puces.find(puce => puce.dataset.filtre === filtreActif);
}

function mettreAJourPuces() {
    for (const puce of puces) {
        puce.setAttribute("aria-pressed", String(puce.dataset.filtre === filtreActif));
    }
}

function mettreAJourAdresse() {
    const nouvelle = new URL(location.href);
    if (filtreActif === "tout") {
        nouvelle.searchParams.delete("filtre");
    } else {
        nouvelle.searchParams.set("filtre", filtreActif);
    }
    history.replaceState(null, "", nouvelle);
}

function infosRestaurant(restaurant) {
    return [restaurant.cuisineType, restaurant.restaurantType, restaurant.pickupLocation, GAMMES_DE_PRIX[restaurant.priceRange]]
        .filter(Boolean).join(" · ");
}

function creerCarte(restaurant) {
    const carte = modele.content.firstElementChild.cloneNode(true);

    const lien = carte.querySelector(".carte-restaurant__lien");
    lien.href = `${PAGES.restaurant}?id=${encodeURIComponent(restaurant.id)}`;
    lien.textContent = restaurant.name;

    carte.querySelector(".carte-restaurant__infos").textContent = infosRestaurant(restaurant);

    const photo = carte.querySelector(".carte-restaurant__photo");
    if (restaurant.imageUrl) {
        photo.src = photoRestaurant(restaurant.id);
    } else {
        photo.remove();
    }
    return carte;
}

function afficherMessage(texte, action) {
    const bloc = document.createElement("div");
    bloc.className = "carte accueil__message";
    const paragraphe = document.createElement("p");
    paragraphe.textContent = texte;
    bloc.append(paragraphe);
    if (action) {
        const bouton = document.createElement("button");
        bouton.type = "button";
        bouton.className = "bouton bouton--secondaire";
        bouton.textContent = action.libelle;
        bouton.addEventListener("click", action.auClic);
        bloc.append(bouton);
    }
    zone.replaceChildren(bloc);
}

function afficherRestaurants(restaurants) {
    if (restaurants.length === 0) {
        const texte = recherche
            ? `Aucun restaurant ne correspond à « ${recherche} » avec ce filtre.`
            : "Aucun restaurant ne correspond à ce filtre pour le moment.";
        afficherMessage(texte, { libelle: "Voir tous les restaurants", auClic: () => location.assign(PAGES.accueil) });
        messageResultats.textContent = "Aucun restaurant trouvé.";
        return;
    }

    const liste = document.createElement("ul");
    liste.className = "accueil__liste";
    liste.setAttribute("role", "list");
    liste.append(...restaurants.map(creerCarte));
    zone.replaceChildren(liste);
    messageResultats.textContent = `${restaurants.length} restaurant${restaurants.length > 1 ? "s" : ""} trouvé${restaurants.length > 1 ? "s" : ""}.`;
}

async function chargerRestaurants() {
    const numero = ++numeroChargement;
    const puce = puceActive();
    zone.setAttribute("aria-busy", "true");

    try {
        const restaurants = await listerRestaurants({
            recherche,
            cuisines: puce.dataset.cuisine ? [puce.dataset.cuisine] : [],
            gammes: puce.dataset.gamme ? [puce.dataset.gamme] : []
        });
        if (numero === numeroChargement) {
            afficherRestaurants(restaurants);
        }
    } catch (erreur) {
        if (numero === numeroChargement) {
            const texte = erreur instanceof ErreurApi ? erreur.message : "Une erreur inattendue est survenue.";
            afficherMessage(texte, { libelle: "Réessayer", auClic: chargerRestaurants });
            messageResultats.textContent = "Les restaurants n'ont pas pu être chargés.";
        }
    } finally {
        if (numero === numeroChargement) {
            zone.removeAttribute("aria-busy");
        }
    }
}

for (const puce of puces) {
    puce.addEventListener("click", () => {
        if (puce.dataset.filtre === filtreActif) {
            return;
        }
        filtreActif = puce.dataset.filtre;
        mettreAJourPuces();
        mettreAJourAdresse();
        chargerRestaurants();
    });
}

if (recherche) {
    titre.textContent = `Résultats pour « ${recherche} »`;
    document.title = `Recherche « ${recherche} » – ${NOM_SITE}`;
}

mettreAJourPuces();
chargerRestaurants();

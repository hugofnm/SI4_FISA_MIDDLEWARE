import { lireCompteSiConnecte } from "../../utils/api/compte.js";
import { lieuParId } from "../../utils/lieux.js";
import { NOM_SITE, PAGES } from "../../utils/site.js";
import { CLES, EVENEMENT_LIEU, EVENEMENT_PANIER, lire, nombreArticles } from "../../utils/stockage.js";

const LIENS = [
    { cle: "decouvrir", libelle: "Découvrir", href: PAGES.accueil },
    { cle: "commandes", libelle: "Commandes", href: PAGES.commandes },
    { cle: "profil", libelle: "Profil", href: PAGES.profil }
];

// liens en plus selon le rôle keycloak
const ESPACES = [
    { cle: "livreur", role: "livreur", libelle: "Espace livreur", href: PAGES.livreur },
    { cle: "campus", role: "admin", libelle: "Espace campus", href: PAGES.campus }
];

const MODELE = `
    <header class="en-tete">
        <div class="en-tete__interieur conteneur">
            <a class="en-tete__logo"></a>
            <p class="en-tete__adresse">
                <span class="en-tete__point" aria-hidden="true"></span>
                <span class="visuellement-cache">Adresse de livraison :</span>
                <span class="en-tete__adresse-texte"></span>
            </p>
            <form class="en-tete__recherche" role="search" hidden>
                <label class="visuellement-cache" for="recherche-globale">Rechercher un restaurant, un plat ou une cuisine</label>
                <span class="en-tete__loupe" aria-hidden="true">⌕</span>
                <input class="en-tete__saisie" id="recherche-globale" type="search" name="q" placeholder="Restaurant, plat, cuisine…" autocomplete="off">
            </form>
            <nav class="en-tete__navigation" aria-label="Navigation principale">
                <ul class="en-tete__menu"></ul>
            </nav>
            <a class="en-tete__panier">
                <span>Panier</span>
                <span aria-hidden="true">·</span>
                <span class="en-tete__compteur"></span>
                <span class="visuellement-cache en-tete__compteur-texte"></span>
            </a>
        </div>
    </header>
`;

class EnTete extends HTMLElement {
    connectedCallback() {
        this.innerHTML = MODELE;

        const logo = this.querySelector(".en-tete__logo");
        logo.href = PAGES.accueil;
        logo.textContent = NOM_SITE;

        this.majLieu = () => {
            this.querySelector(".en-tete__adresse-texte").textContent = lieuParId(lire(CLES.lieu)).titre;
        };
        window.addEventListener(EVENEMENT_LIEU, this.majLieu);
        this.majLieu();

        if (this.hasAttribute("recherche")) {
            const formulaire = this.querySelector(".en-tete__recherche");
            formulaire.hidden = false;
            formulaire.action = PAGES.accueil;
            formulaire.querySelector("input").value = new URLSearchParams(location.search).get("q") ?? "";
        }

        this.pageActive = this.getAttribute("page-active");
        this.menu = this.querySelector(".en-tete__menu");
        // espace livreur ou campus : pas de panier ni d'adresse
        const espace = ESPACES.find(e => e.cle === this.getAttribute("espace"));
        if (espace) {
            this.querySelector(".en-tete__adresse").hidden = true;
            this.querySelector(".en-tete__panier").hidden = true;
            logo.href = espace.href;
            this.ajouterLien({ cle: espace.cle, libelle: espace.libelle, href: espace.href });
            this.ajouterLien({ cle: "decouvrir", libelle: "Site client", href: PAGES.accueil });
            this.ajouterLien(LIENS[2]);
        } else {
            LIENS.forEach(lien => this.ajouterLien(lien));
            this.adapterAuCompte();
        }

        this.querySelector(".en-tete__panier").href = PAGES.panier;
        this.majCompteur = () => this.mettreAJourPanier();
        window.addEventListener(EVENEMENT_PANIER, this.majCompteur);
        this.mettreAJourPanier();
    }

    ajouterLien(lien, avant = null) {
        const element = document.createElement("a");
        element.className = "en-tete__lien";
        element.href = lien.href;
        element.textContent = lien.libelle;
        if (lien.cle === this.pageActive) {
            element.setAttribute("aria-current", "page");
        }
        const item = document.createElement("li");
        item.append(element);
        this.menu.insertBefore(item, avant);
    }

    afficherConnexion() {
        const lien = this.menu.querySelector(`a[href="${PAGES.profil}"]`);
        if (!lien) return;
        const retour = `${location.pathname}${location.search}`;
        lien.href = `${PAGES.connexion}?retour=${encodeURIComponent(retour)}`;
        lien.textContent = "Se connecter";
        lien.removeAttribute("aria-current");
    }

    // pas connecté : « Se connecter » à la place de « Profil » ; connecté : les espaces de ses rôles
    async adapterAuCompte() {
        let compte;
        try {
            compte = await lireCompteSiConnecte();
        } catch {
            // passerelle indisponible : on ne sait pas, on laisse « Profil »
            return;
        }
        if (!compte) {
            this.afficherConnexion();
            return;
        }
        const roles = compte.roles ?? [];
        for (const espace of ESPACES) {
            if (roles.includes(espace.role)) {
                this.ajouterLien(espace, this.menu.lastElementChild);
            }
        }
    }

    disconnectedCallback() {
        window.removeEventListener(EVENEMENT_PANIER, this.majCompteur);
        window.removeEventListener(EVENEMENT_LIEU, this.majLieu);
    }

    mettreAJourPanier() {
        const nombre = nombreArticles();
        this.querySelector(".en-tete__compteur").textContent = String(nombre);
        this.querySelector(".en-tete__compteur-texte").textContent = `, ${nombre} article${nombre > 1 ? "s" : ""}`;
    }
}

customElements.define("pm-en-tete", EnTete);

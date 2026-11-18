import { lieuParId } from "../../utils/lieux.js";
import { NOM_SITE, PAGES } from "../../utils/site.js";
import { CLES, EVENEMENT_LIEU, EVENEMENT_PANIER, lire, nombreArticles } from "../../utils/stockage.js";

const LIENS = [
    { cle: "decouvrir", libelle: "Découvrir", href: PAGES.accueil },
    { cle: "commandes", libelle: "Commandes", href: PAGES.commandes },
    { cle: "profil", libelle: "Profil", href: PAGES.profil }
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

        const pageActive = this.getAttribute("page-active");
        const menu = this.querySelector(".en-tete__menu");
        for (const lien of LIENS) {
            const element = document.createElement("a");
            element.className = "en-tete__lien";
            element.href = lien.href;
            element.textContent = lien.libelle;
            if (lien.cle === pageActive) {
                element.setAttribute("aria-current", "page");
            }
            const item = document.createElement("li");
            item.append(element);
            menu.append(item);
        }

        this.querySelector(".en-tete__panier").href = PAGES.panier;
        this.majCompteur = () => this.mettreAJourPanier();
        window.addEventListener(EVENEMENT_PANIER, this.majCompteur);
        this.mettreAJourPanier();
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

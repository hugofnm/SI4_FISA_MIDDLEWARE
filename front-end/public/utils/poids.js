// le COO ne donne pas le poids des plats : on l'estime selon la catégorie (en kg, emballage compris)
const POIDS_PAR_CATEGORIE = {
    ENTREE: 0.3,
    PLAT_CHAUD: 0.5,
    PLAT_FROID: 0.4,
    DESSERT: 0.2,
    BOISSON: 0.35
};
const POIDS_INCONNU = 0.4;

// lignes du panier + carte du restaurant -> poids total en kg
export function poidsPanier(lignes, carte = []) {
    const categories = new Map(carte.map(plat => [plat.id, plat.category]));
    const total = lignes.reduce((somme, ligne) => {
        // un plat avec suppléments a pour id "plat+supplement+..."
        const categorie = categories.get(String(ligne.dishId).split("+")[0]);
        return somme + ligne.quantity * (POIDS_PAR_CATEGORIE[categorie] ?? POIDS_INCONNU);
    }, 0);
    return Math.round(total * 100) / 100;
}

export function formaterPoids(kg) {
    return kg < 1 ? `${Math.round(kg * 1000)} g` : `${kg.toLocaleString("fr-FR", { maximumFractionDigits: 2 })} kg`;
}

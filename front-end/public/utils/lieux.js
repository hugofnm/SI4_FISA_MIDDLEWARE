// PS7 veut des coordonnées GPS, le COO n'a que du texte
// positions OpenStreetMap

const CENTRE_LIVRAISON = { latitude: 45.7852, longitude: 4.8419 };

export const LIEUX_LIVRAISON = [
    { id: "L1", titre: "Entrée Ouest", adresse: "Rue de l'Oratoire, Lyon", position: { latitude: 45.784258, longitude: 4.840034 } },
    { id: "L2", titre: "Entrée Nord", adresse: "Rue de Margnolles, Caluire-et-Cuire", position: { latitude: 45.787870, longitude: 4.843133 } },
    { id: "L3", titre: "Entrée Est", adresse: "Rue de l'Orangerie, Lyon", position: { latitude: 45.783486, longitude: 4.842457 } }
];

// emplacements des restaurants (pickupLocation du COO)
const RETRAITS = [
    { rue: "Rue Pasteur", position: { latitude: 45.790296, longitude: 4.841807 } },
    { rue: "Avenue Leclerc", position: { latitude: 45.744016, longitude: 4.829962 } },
    { rue: "Rue Abbé Lemire", position: { latitude: 45.787994, longitude: 4.846837 } },
    { rue: "Quai Bellevue", position: { latitude: 45.782590, longitude: 4.844129 } },
    { rue: "Place Commandant Arnaud", position: { latitude: 45.779776, longitude: 4.835381 } },
    { rue: "Grande Rue de la Croix-Rousse", position: { latitude: 45.776191, longitude: 4.832355 } },
    { rue: "Allée Achille Lignon", position: { latitude: 45.783950, longitude: 4.852546 } },
    { rue: "Rue Président Édouard Herriot", position: { latitude: 45.765499, longitude: 4.834347 } },
    { rue: "Place du Marché", position: { latitude: 45.774500, longitude: 4.805446 } },
    { rue: "Rue de Cuire", position: { latitude: 45.777338, longitude: 4.830061 } }
];

export function lieuParId(id) {
    return LIEUX_LIVRAISON.find(lieu => lieu.id === id) ?? LIEUX_LIVRAISON[0];
}

export function lieuParTitre(titre) {
    return LIEUX_LIVRAISON.find(lieu => lieu.titre === titre) ?? null;
}

export function positionRetrait(restaurant) {
    const nom = restaurant?.name ?? "Restaurant";
    const adresse = (restaurant?.pickupLocation ?? "").toLowerCase();
    let retrait = RETRAITS.find(r => adresse.includes(r.rue.toLowerCase()));
    // adresse inconnue : on lui donne toujours le même emplacement d'après son nom
    if (!retrait && restaurant?.name) {
        let somme = 0;
        for (const lettre of nom) somme += lettre.charCodeAt(0);
        retrait = RETRAITS[somme % RETRAITS.length];
    }
    return { ...(retrait?.position ?? CENTRE_LIVRAISON), name: nom };
}

export function positionLivraison(lieu) {
    return { ...lieu.position, name: lieu.titre };
}

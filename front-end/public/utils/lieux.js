// PS7 veut des coordonnées GPS, le COO n'a que du texte
// positions OpenStreetMap

const CENTRE_CAMPUS = { latitude: 45.7820, longitude: 4.8700 };

export const LIEUX_LIVRAISON = [
    { id: "bu", titre: "BU Sciences", adresse: "Bibliothèque universitaire Sciences, 20 avenue Gaston Berger, Villeurbanne", position: { latitude: 45.78197, longitude: 4.87049 } },
    { id: "nautibus", titre: "Nautibus", adresse: "Bâtiment Nautibus, rue Ada Byron, Villeurbanne", position: { latitude: 45.78218, longitude: 4.86564 } },
    { id: "insa", titre: "INSA Lyon", adresse: "INSA Lyon, avenue Albert Einstein, Villeurbanne", position: { latitude: 45.78309, longitude: 4.87599 } },
    { id: "astree", titre: "Astrée", adresse: "Bâtiment Astrée, 6 avenue Gaston Berger, Villeurbanne", position: { latitude: 45.78339, longitude: 4.87042 } }
];

// restaurants autour du campus (pickupLocation du COO)
const RETRAITS = [
    { debut: "Place Charles Hernu", position: { latitude: 45.77019, longitude: 4.86353 } },
    { debut: "Part-Dieu", position: { latitude: 45.76133, longitude: 4.85590 } },
    { debut: "Place de la Croix-Rousse", position: { latitude: 45.77489, longitude: 4.83208 } }
];

export function lieuParId(id) {
    return LIEUX_LIVRAISON.find(lieu => lieu.id === id) ?? LIEUX_LIVRAISON[0];
}

export function lieuParTitre(titre) {
    return LIEUX_LIVRAISON.find(lieu => lieu.titre === titre) ?? null;
}

export function positionRetrait(restaurant) {
    const retrait = RETRAITS.find(r => (restaurant?.pickupLocation ?? "").startsWith(r.debut));
    return { ...(retrait?.position ?? CENTRE_CAMPUS), name: restaurant?.name ?? "Restaurant" };
}

export function positionLivraison(lieu) {
    return { ...lieu.position, name: lieu.titre };
}

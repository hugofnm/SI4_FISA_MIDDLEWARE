// Le COO garde des adresses en texte, PS7 a besoin de coordonnées GPS.
// On livre sur le campus des Templiers : quelques lieux connus, avec des positions approximatives.

const CENTRE_CAMPUS = { latitude: 43.6155, longitude: 7.0718 };

export const LIEUX_LIVRAISON = [
    { id: "bu", titre: "BU", adresse: "Bibliothèque universitaire, campus des Templiers, Biot", position: { latitude: 43.6163, longitude: 7.0703 } },
    { id: "templiers-ouest", titre: "Templiers Ouest", adresse: "Bâtiment Templiers Ouest, 930 route des Colles, Biot", position: { latitude: 43.6151, longitude: 7.0709 } },
    { id: "templiers-est", titre: "Templiers Est", adresse: "Bâtiment Templiers Est, 930 route des Colles, Biot", position: { latitude: 43.6158, longitude: 7.0733 } },
    { id: "residence", titre: "Résidence étudiante", adresse: "Résidence universitaire, route des Colles, Biot", position: { latitude: 43.6142, longitude: 7.0741 } }
];

// lieux de retrait des restaurants (pickupLocation du COO, ex. « Bâtiment E - comptoir »)
const RETRAITS = [
    { debut: "Bâtiment Templiers", position: { latitude: 43.6157, longitude: 7.0722 } },
    { debut: "Bâtiment E", position: { latitude: 43.6149, longitude: 7.0697 } },
    { debut: "Bâtiment O", position: { latitude: 43.6166, longitude: 7.0727 } }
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

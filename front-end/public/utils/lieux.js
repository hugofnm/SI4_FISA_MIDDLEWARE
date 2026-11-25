// lieux de livraison du campus pour les cartes (positions OpenStreetMap) ;
// c'est le COO qui envoie à PS7 les positions du devis (Ps7Places)

export const LIEUX_LIVRAISON = [
    { id: "L1", titre: "Entrée Ouest", adresse: "Rue de l'Oratoire, Lyon", position: { latitude: 45.784258, longitude: 4.840034 } },
    { id: "L2", titre: "Entrée Nord", adresse: "Rue de Margnolles, Caluire-et-Cuire", position: { latitude: 45.787870, longitude: 4.843133 } },
    { id: "L3", titre: "Entrée Est", adresse: "Rue de l'Orangerie, Lyon", position: { latitude: 45.783486, longitude: 4.842457 } }
];

export function lieuParId(id) {
    return LIEUX_LIVRAISON.find(lieu => lieu.id === id) ?? LIEUX_LIVRAISON[0];
}

export function lieuParTitre(titre) {
    return LIEUX_LIVRAISON.find(lieu => lieu.titre === titre) ?? null;
}

export function positionLivraison(lieu) {
    return { ...lieu.position, name: lieu.titre };
}

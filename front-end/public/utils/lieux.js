// lieux de livraison du campus pour les cartes (positions OpenStreetMap) ;
// c'est le COO qui envoie à PS7 les positions du devis (Ps7Places)

export const LIEUX_LIVRAISON = [
    { id: "L1", titre: "Entrée Ouest", adresse: "Rue de l'Oratoire, Lyon", position: { latitude: 45.784258, longitude: 4.840034 } },
    { id: "L2", titre: "Entrée Nord", adresse: "Rue de Margnolles, Caluire-et-Cuire", position: { latitude: 45.787870, longitude: 4.843133 } },
    { id: "L3", titre: "Entrée Est", adresse: "Rue de l'Orangerie, Lyon", position: { latitude: 45.783486, longitude: 4.842457 } }
];

// point de rendez-vous des livreurs : le barycentre des 10 restaurants de démo (positions de Ps7Places côté COO),
// à moins de 10 km de chacun, donc compté par PS7 pour tous les devis ; un livreur qui passe en ligne y apparaît
export const RENDEZ_VOUS = { titre: "Point de rendez-vous", position: { latitude: 45.776215, longitude: 4.835287 } };

export function lieuParId(id) {
    return LIEUX_LIVRAISON.find(lieu => lieu.id === id) ?? LIEUX_LIVRAISON[0];
}

export function lieuParTitre(titre) {
    return LIEUX_LIVRAISON.find(lieu => lieu.titre === titre) ?? null;
}

export function positionLivraison(lieu) {
    return { ...lieu.position, name: lieu.titre };
}

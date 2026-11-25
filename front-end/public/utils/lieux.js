// lieux de livraison du campus pour les cartes (positions OpenStreetMap) ;
// c'est le COO qui envoie à PS7 les positions du devis (Ps7Places)

export const LIEUX_LIVRAISON = [
    { id: "L1", titre: "Entrée Ouest", adresse: "Rue de l'Oratoire, Lyon", position: { latitude: 45.784258, longitude: 4.840034 } },
    { id: "L2", titre: "Entrée Nord", adresse: "Rue de Margnolles, Caluire-et-Cuire", position: { latitude: 45.787870, longitude: 4.843133 } },
    { id: "L3", titre: "Entrée Est", adresse: "Rue de l'Orangerie, Lyon", position: { latitude: 45.783486, longitude: 4.842457 } }
];

// centre du campus de la Doua : un livreur qui passe en ligne est supposé y être
export const CAMPUS = { titre: "Campus", position: { latitude: 45.785400, longitude: 4.841600 } };

const METRES_PAR_DEGRE = 111_320;

// un point à une distance (entre min et max mètres) et dans une direction au hasard autour de centre ;
// à quelques centaines de mètres on peut traiter la Terre comme plate
export function pointAuHasard(centre, minMetres, maxMetres) {
    const distance = minMetres + Math.random() * (maxMetres - minMetres);
    const angle = Math.random() * 2 * Math.PI;
    return {
        latitude: centre.latitude + distance * Math.cos(angle) / METRES_PAR_DEGRE,
        longitude: centre.longitude + distance * Math.sin(angle) / (METRES_PAR_DEGRE * Math.cos(centre.latitude * Math.PI / 180))
    };
}

export function lieuParId(id) {
    return LIEUX_LIVRAISON.find(lieu => lieu.id === id) ?? LIEUX_LIVRAISON[0];
}

export function lieuParTitre(titre) {
    return LIEUX_LIVRAISON.find(lieu => lieu.titre === titre) ?? null;
}

export function positionLivraison(lieu) {
    return { ...lieu.position, name: lieu.titre };
}

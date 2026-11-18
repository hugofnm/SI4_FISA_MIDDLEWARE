// Version de test de la connexion, en attendant la passerelle de sécurité (type Keycloak).
// À supprimer quand la vraie connexion sera branchée.

// Compte de test (même forme que l'utilisateur de l'API COO : id, username, campusStatus).
// Le mot de passe sert seulement de référence pour créer ce compte dans Keycloak :
// il n'est jamais enregistré dans le navigateur.
export const COMPTE_TEST = {
    id: "b0b2170e-6767-4a1e-9e5a-5a0c15a9e067",
    username: "BobZito",
    motDePasse: "JaimeLaSaucisse67",
    campusStatus: "STUDENT"
};

// Ce qui est écrit dans CLES.utilisateur : le compte sans le mot de passe.
export function utilisateurDeTest() {
    const { motDePasse: _, ...utilisateur } = COMPTE_TEST;
    return utilisateur;
}

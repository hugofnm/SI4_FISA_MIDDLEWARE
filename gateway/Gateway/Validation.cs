using Polyveroo.SharedLibrary.Models;
using Polyveroo.SharedLibrary.Models.Enums;

namespace Gateway;

// validation des paramètres à l'entrée de la passerelle, avant tout appel à PS7 : null = valide, sinon l'erreur 400 à renvoyer
public static class Validation
{
    public const int LongueurMaxNom = 200;

    // position envoyée par un livreur : latitude dans [-90, 90], longitude dans [-180, 180], nombres finis, nom court
    public static IResult? Position(Position? position)
    {
        if (position is null)
            return Erreurs.Resultat(StatusCodes.Status400BadRequest, "La position est obligatoire.");
        var erreurs = position.Validate("Position");
        if (position.Name is { Length: > LongueurMaxNom })
            erreurs.Add($"Position.Name ne doit pas dépasser {LongueurMaxNom} caractères.");
        return erreurs.Count == 0 ? null : Erreurs.Resultat(StatusCodes.Status400BadRequest, string.Join(" ", erreurs));
    }

    // statut demandé par un livreur (le JSON accepte aussi un nombre, qui doit être une valeur connue)
    public static IResult? Statut(DriverStatus statut) => Enum.IsDefined(statut)
        ? null
        : Erreurs.Resultat(StatusCodes.Status400BadRequest, $"Statut inconnu. Valeurs possibles : {string.Join(", ", Enum.GetNames<DriverStatus>())}.");

    // motif d'échec choisi par le livreur
    public static IResult? Motif(FailureReason motif) => Enum.IsDefined(motif)
        ? null
        : Erreurs.Resultat(StatusCodes.Status400BadRequest, $"Motif inconnu. Valeurs possibles : {string.Join(", ", Enum.GetNames<FailureReason>())}.");
}

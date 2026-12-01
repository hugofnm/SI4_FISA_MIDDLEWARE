namespace Gateway;

// même format que les erreurs du COO
public record ErreurApi(int Status, string Message);

public static class Erreurs
{
    // erreur JSON { status, message } renvoyée par un endpoint (return Erreurs.Resultat(...)). Utilisée dans toute la passerelle
    public static IResult Resultat(int statut, string message) =>
        Results.Json(new ErreurApi(statut, message), statusCode: statut);

    // même erreur JSON, écrite directement dans la réponse : pour les middlewares (ControleAcces, cookie 401/403, anti CSRF, ErreursRelais)
    public static Task Ecrire(HttpContext context, int statut, string message)
    {
        context.Response.StatusCode = statut;
        return context.Response.WriteAsJsonAsync(new ErreurApi(statut, message));
    }
}

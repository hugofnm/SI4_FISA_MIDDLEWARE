namespace Gateway;

// même format que les erreurs du COO
public record ErreurApi(int Status, string Message);

public static class Erreurs
{
    public static IResult Resultat(int statut, string message) =>
        Results.Json(new ErreurApi(statut, message), statusCode: statut);

    public static Task Ecrire(HttpContext context, int statut, string message)
    {
        context.Response.StatusCode = statut;
        return context.Response.WriteAsJsonAsync(new ErreurApi(statut, message));
    }
}

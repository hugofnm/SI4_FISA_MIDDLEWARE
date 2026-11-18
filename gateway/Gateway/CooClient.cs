using System.Security.Claims;
using Microsoft.Extensions.Caching.Memory;

namespace Gateway;

public record CompteCoo(Guid Id, string Username, string? CampusStatus);

public record Proprietaire(Guid? UserId, int Statut, string? Corps, string? TypeContenu);

// appels de la passerelle elle-même au COO : lien entre le compte Keycloak et le compte COO, propriétaire d'une commande
public sealed class CooClient(HttpClient http, IMemoryCache cache)
{
    private static readonly string[] StatutsCampus = ["STUDENT", "STAFF", "NONE"];
    // le client HTTP typé est recréé à chaque requête, le verrou doit être partagé
    private static readonly SemaphoreSlim Verrou = new(1, 1);

    // le COO génère ses propres identifiants : on retrouve le compte par son nom, et on le crée s'il n'existe pas.
    // Cache court parce qu'en stockage mémoire le COO change d'identifiants à chaque redémarrage
    public async Task<CompteCoo> CompteAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var username = user.Identity?.Name;
        if (string.IsNullOrEmpty(username))
            throw new InvalidOperationException("La session n'a pas de nom d'utilisateur (claim preferred_username).");

        var cle = "compte:" + username;
        if (cache.TryGetValue(cle, out CompteCoo? compte) && compte is not null)
            return compte;

        await Verrou.WaitAsync(ct);
        try
        {
            if (cache.TryGetValue(cle, out compte) && compte is not null)
                return compte;

            var comptes = await http.GetFromJsonAsync<List<CompteCoo>>("/api/users", ct) ?? [];
            compte = comptes.FirstOrDefault(c => c.Username == username);
            if (compte is null)
            {
                using var reponse = await http.PostAsJsonAsync("/api/users",
                    new { username, campusStatus = StatutCampus(user) }, ct);
                reponse.EnsureSuccessStatusCode();
                compte = await reponse.Content.ReadFromJsonAsync<CompteCoo>(ct)
                         ?? throw new HttpRequestException("Le COO n'a pas renvoyé le compte créé.");
            }

            cache.Set(cle, compte, TimeSpan.FromMinutes(5));
            return compte;
        }
        finally
        {
            Verrou.Release();
        }
    }

    // le propriétaire d'une commande ne change jamais, on peut le garder plus longtemps
    public async Task<Proprietaire> ProprietaireAsync(string orderId, CancellationToken ct)
    {
        var cle = "commande:" + orderId;
        if (cache.TryGetValue(cle, out Guid userId))
            return new Proprietaire(userId, StatusCodes.Status200OK, null, null);

        using var reponse = await http.GetAsync($"/api/orders/{Uri.EscapeDataString(orderId)}", ct);
        if (!reponse.IsSuccessStatusCode)
        {
            // erreur du COO (400 identifiant invalide, 404 commande inconnue...) renvoyée telle quelle
            return new Proprietaire(null, (int)reponse.StatusCode, await reponse.Content.ReadAsStringAsync(ct),
                reponse.Content.Headers.ContentType?.ToString());
        }

        var commande = await reponse.Content.ReadFromJsonAsync<CommandeCoo>(ct)
                       ?? throw new HttpRequestException("Le COO a renvoyé une commande vide.");
        cache.Set(cle, commande.UserId, TimeSpan.FromMinutes(30));
        return new Proprietaire(commande.UserId, StatusCodes.Status200OK, null, null);
    }

    public static bool EstPanne(Exception e, HttpContext context) =>
        e is HttpRequestException || (e is TaskCanceledException && !context.RequestAborted.IsCancellationRequested);

    public static IResult Erreur(Exception e) => e is TaskCanceledException
        ? Erreurs.Resultat(StatusCodes.Status504GatewayTimeout, "Le service de commande n'a pas répondu à temps.")
        : Erreurs.Resultat(StatusCodes.Status502BadGateway, "Le service de commande est injoignable.");

    private static string StatutCampus(ClaimsPrincipal user)
    {
        var statut = user.FindFirst(Authentification.ClaimStatutCampus)?.Value;
        return statut is not null && StatutsCampus.Contains(statut) ? statut : "NONE";
    }

    private record CommandeCoo(Guid UserId);
}

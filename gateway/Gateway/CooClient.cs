using System.Security.Claims;
using Microsoft.Extensions.Caching.Memory;

namespace Gateway;

public record CompteCoo(Guid Id, string Username, string? CampusStatus);

public record Proprietaire(Guid? UserId, int Statut, string? Corps, string? TypeContenu);

// livraison d'une commande vue par le COO (Statut/Corps/TypeContenu : réponse d'erreur du COO à relayer)
public record SuiviCoo(Guid? FollowId, string? Status, int Statut, string? Corps, string? TypeContenu);

// appels au COO pour l'authentification (comptes) et le contrôle d'accès (propriétaire d'une commande).
// Aucun appel de livraison : le COO va lui-même chercher l'état de ses missions PS7
public sealed class CooClient(HttpClient http, IMemoryCache cache)
{
    private static readonly string[] StatutsCampus = ["STUDENT", "STAFF", "NONE"];
    // static car le client typé est recréé à chaque requête
    private static readonly SemaphoreSlim Verrou = new(1, 1);

    // retrouve le compte COO de l'utilisateur par son username Keycloak, sinon le crée (gardé 5 min en cache). Appelée par ControleAcces avant chaque requête au COO, par /api/me et par la vérification du tracé PS7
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

    // renvoie l'utilisateur à qui appartient une commande (gardé 30 min en cache), ou l'erreur du COO. Appelée par ControleAcces et Ps7Endpoints pour vérifier qu'on touche à sa propre commande
    public async Task<Proprietaire> ProprietaireAsync(string orderId, CancellationToken ct)
    {
        var cle = "commande:" + orderId;
        if (cache.TryGetValue(cle, out Guid userId))
            return new Proprietaire(userId, StatusCodes.Status200OK, null, null);

        using var reponse = await http.GetAsync($"/api/orders/{Uri.EscapeDataString(orderId)}", ct);
        if (!reponse.IsSuccessStatusCode)
        {
            return new Proprietaire(null, (int)reponse.StatusCode, await reponse.Content.ReadAsStringAsync(ct),
                reponse.Content.Headers.ContentType?.ToString());
        }

        var commande = await reponse.Content.ReadFromJsonAsync<CommandeCoo>(ct)
                       ?? throw new HttpRequestException("Le COO a renvoyé une commande vide.");
        cache.Set(cle, commande.UserId, TimeSpan.FromMinutes(30));
        return new Proprietaire(commande.UserId, StatusCodes.Status200OK, null, null);
    }

    // état de la livraison d'une commande (followId attribué à l'acceptation par un livreur, statut COO), ou l'erreur du COO.
    // Appelée par SuiviEndpoints : le followId vient du COO, jamais du navigateur
    public async Task<SuiviCoo> SuiviAsync(Guid orderId, CancellationToken ct)
    {
        using var reponse = await http.GetAsync($"/api/orders/{orderId:D}/delivery", ct);
        if (!reponse.IsSuccessStatusCode)
        {
            return new SuiviCoo(null, null, (int)reponse.StatusCode, await reponse.Content.ReadAsStringAsync(ct),
                reponse.Content.Headers.ContentType?.ToString());
        }
        var livraison = await reponse.Content.ReadFromJsonAsync<LivraisonCoo>(ct)
                        ?? throw new HttpRequestException("Le COO a renvoyé une livraison vide.");
        return new SuiviCoo(Guid.TryParse(livraison.FollowId, out var followId) ? followId : null, livraison.Status,
            StatusCodes.Status200OK, null, null);
    }

    // true si l'erreur vient d'un COO éteint ou trop lent (et pas d'un navigateur qui a abandonné la requête). Utilisée dans les catch autour des appels à CooClient
    public static bool EstPanne(Exception e, HttpContext context) =>
        e is HttpRequestException || (e is TaskCanceledException && !context.RequestAborted.IsCancellationRequested);

    // transforme cette panne en erreur JSON 502 (injoignable) ou 504 (trop lent) pour le front. Utilisée avec EstPanne
    public static IResult Erreur(Exception e) => e is TaskCanceledException
        ? Erreurs.Resultat(StatusCodes.Status504GatewayTimeout, "Le service de commande n'a pas répondu à temps.")
        : Erreurs.Resultat(StatusCodes.Status502BadGateway, "Le service de commande est injoignable.");

    // statut campus lu dans le jeton Keycloak (STUDENT, STAFF ou NONE), envoyé au COO à la création du compte. Utilisée par CompteAsync
    private static string StatutCampus(ClaimsPrincipal user)
    {
        var statut = user.FindFirst(Authentification.ClaimStatutCampus)?.Value;
        return statut is not null && StatutsCampus.Contains(statut) ? statut : "NONE";
    }

    private record CommandeCoo(Guid UserId);

    private record LivraisonCoo(string? FollowId, string? Status);
}

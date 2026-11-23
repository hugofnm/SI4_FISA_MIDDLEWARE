using System.Security.Claims;
using Microsoft.Extensions.Caching.Memory;

namespace Gateway;

public record CompteCoo(Guid Id, string Username, string? CampusStatus);

public record Proprietaire(Guid? UserId, int Statut, string? Corps, string? TypeContenu);

public sealed class CooClient(HttpClient http, IMemoryCache cache)
{
    private static readonly string[] StatutsCampus = ["STUDENT", "STAFF", "NONE"];
    // static car le client typé est recréé à chaque requête
    private static readonly SemaphoreSlim Verrou = new(1, 1);

    // on retrouve le compte COO par le username, sinon on le crée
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

    // statut actuel de la commande (pas en cache, il change)
    public async Task<string?> StatutCommandeAsync(Guid orderId, CancellationToken ct)
    {
        var commande = await http.GetFromJsonAsync<StatutCoo>($"/api/orders/{orderId}", ct);
        return commande?.Status;
    }

    // statuts envoyés un par un, le COO ignore ceux qui ne suivent pas la séquence
    // false si le COO est injoignable (on pourra réessayer)
    public async Task<bool> StatutsLivraisonAsync(Guid orderId, IEnumerable<string> statuts, ILogger logger)
    {
        foreach (var statut in statuts)
        {
            try
            {
                using var reponse = await http.PostAsJsonAsync($"/api/deliveries/{orderId}/status", new { status = statut });
                if (!reponse.IsSuccessStatusCode)
                    logger.LogWarning("Statut {Statut} refusé par le COO pour {OrderId} : {Code}", statut, orderId, (int)reponse.StatusCode);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                logger.LogWarning("Statut {Statut} pas envoyé au COO pour {OrderId} : {Message}", statut, orderId, e.Message);
                return false;
            }
        }
        return true;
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

    private record StatutCoo(string? Status);
}

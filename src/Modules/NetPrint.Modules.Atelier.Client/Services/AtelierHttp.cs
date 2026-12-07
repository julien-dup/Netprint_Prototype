using System.Net;
using System.Net.Http.Json;
using NetPrint.Modules.Atelier.Partage;

namespace NetPrint.Modules.Atelier.Client.Services;

// Service de la tablette : appels à l'API du module (même origine, cookie de session joint par le navigateur).
// 401 = pas ou plus de session (retour à la connexion de l'atelier) ; 403 = droit refusé ; 400 = refus métier
// (RefusApi : message et SSCC en cause).
internal sealed class AtelierHttp(HttpClient http) : IAtelier
{
    private static string Adresse(string chemin) => (AdressesAtelier.Api + chemin).TrimStart('/');

    public async Task<SessionAtelier> SessionAsync(CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(AdressesAtelier.Session.TrimStart('/'), ct);
        return await Lire<SessionAtelier>(reponse, ct);
    }

    public async Task<FicheUnite> FicheUniteAsync(string sscc, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse($"/unite?sscc={Uri.EscapeDataString(sscc ?? "")}"), ct);
        return await Lire<FicheUnite>(reponse, ct);
    }

    public async Task<IReadOnlyList<UniteControlee>> ControlerAsync(ControleUnites controle, CancellationToken ct = default)
    {
        using var reponse = await http.PostAsJsonAsync(Adresse("/controle"), controle, ct);
        return await Lire<List<UniteControlee>>(reponse, ct);
    }

    public async Task<DeclarationFaite> DeclarerFabricationAsync(DeclarationFabrication declaration, CancellationToken ct = default)
    {
        using var reponse = await http.PostAsJsonAsync(Adresse("/declaration"), declaration, ct);
        return await Lire<DeclarationFaite>(reponse, ct);
    }

    public async Task<StockReference> StockReferenceAsync(string article, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse($"/reference?article={Uri.EscapeDataString(article ?? "")}"), ct);
        return await Lire<StockReference>(reponse, ct);
    }

    public async Task<ContenuEmplacement> ContenuEmplacementAsync(string emplacement, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse($"/emplacement?code={Uri.EscapeDataString(emplacement ?? "")}"), ct);
        return await Lire<ContenuEmplacement>(reponse, ct);
    }

    public async Task<string> ReediterEtiquetteAsync(string sscc, CancellationToken ct = default)
    {
        using var reponse = await http.PostAsJsonAsync(Adresse("/etiquette"), new ReeditionEtiquette(sscc), ct);
        return await Lire<string>(reponse, ct);
    }

    private static async Task<T> Lire<T>(HttpResponseMessage reponse, CancellationToken ct)
    {
        switch (reponse.StatusCode)
        {
            case HttpStatusCode.Unauthorized:
                throw new SessionAtelierExpireeException();
            case HttpStatusCode.Forbidden:
                var texte = await reponse.Content.ReadAsStringAsync(ct);
                throw new AccesAtelierRefuseException(string.IsNullOrWhiteSpace(texte) ? "Accès refusé." : texte);
            case HttpStatusCode.BadRequest:
                RefusApi? refus = null;
                try { refus = await reponse.Content.ReadFromJsonAsync<RefusApi>(ct); }
                catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException) { }
                throw new RefusAtelierException(refus?.Message is { Length: > 0 } m ? m : "Demande refusée par le serveur.", refus?.Sscc ?? "");
        }
        reponse.EnsureSuccessStatusCode();
        return await reponse.Content.ReadFromJsonAsync<T>(ct)
               ?? throw new InvalidOperationException("Réponse vide de l'API de l'atelier.");
    }
}

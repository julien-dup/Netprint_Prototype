using System.Net;
using System.Net.Http.Json;
using NetPrint.Modules.SortiesFabrication.Partage;

namespace NetPrint.Modules.SortiesFabrication.Client.Services;

// Service des sorties de fabrication sur la tablette : appels à l'API du module (même origine, cookie de session joint par
// le navigateur). 401 = pas ou plus de session (retour à la connexion de l'atelier) ; 403 = droit refusé (PRT000P1) ;
// 400 = refus métier (message du serveur).
internal sealed class SortiesFabricationHttp(HttpClient http) : ISortiesFabrication
{
    private static string Adresse(string chemin) => (AdressesSortiesFabrication.Api + chemin).TrimStart('/');

    public async Task<SessionAtelier> SessionAsync(CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(AdressesSortiesFabrication.Session.TrimStart('/'), ct);
        return await Lire<SessionAtelier>(reponse, ct);
    }

    public async Task<OfSortie> ChargerAsync(int numero, string cle, bool avecSoldes, CancellationToken ct = default)
    {
        var requete = $"/of?numero={numero}&cle={Uri.EscapeDataString(cle ?? "")}&avecSoldes={(avecSoldes ? "true" : "false")}";
        using var reponse = await http.GetAsync(Adresse(requete), ct);
        return await Lire<OfSortie>(reponse, ct);
    }

    public async Task<IReadOnlyList<OfTrouve>> RechercherOfsAsync(RechercheOfs criteres, CancellationToken ct = default)
    {
        var requete = $"/ofs?client={Uri.EscapeDataString(criteres.Client ?? "")}&article={Uri.EscapeDataString(criteres.Article ?? "")}"
                      + $"&type={criteres.Type}&avecSoldes={(criteres.AvecSoldes ? "true" : "false")}"
                      + (criteres.Numero is { } n ? $"&numero={n}" : "")
                      + (criteres.CompteGeneral is { } g ? $"&compteGeneral={g}" : "")
                      + (criteres.CompteClient is { } c ? $"&compteClient={c}" : "");
        using var reponse = await http.GetAsync(Adresse(requete), ct);
        return await Lire<List<OfTrouve>>(reponse, ct);
    }

    // Modification : au bureau seulement (décision du 03/12), aucune API pour la tablette
    public Task<OfSortie> ChargerModificationAsync(int numero, string cle, bool avecSoldes, CancellationToken ct = default) =>
        throw new SortieRefuseeException("La modification des sorties se fait au bureau.");

    public Task<ResultatSaisieSorties> EnregistrerModificationAsync(ModificationSorties modification, CancellationToken ct = default) =>
        throw new SortieRefuseeException("La modification des sorties se fait au bureau.");

    public Task<UnitesOf> ChargerUnitesAsync(int numero, string cle, string article, CancellationToken ct = default) =>
        throw new SortieRefuseeException("La modification SSCC se fait au bureau.");

    public Task<ResultatSaisieSorties> EnregistrerUnitesAsync(ModificationUnites modification, CancellationToken ct = default) =>
        throw new SortieRefuseeException("La modification SSCC se fait au bureau.");

    public async Task<ResultatSaisieSorties> EnregistrerAsync(SaisieSorties saisie, CancellationToken ct = default)
    {
        using var reponse = await http.PostAsJsonAsync(Adresse("/saisie"), saisie, ct);
        return await Lire<ResultatSaisieSorties>(reponse, ct);
    }

    private static async Task<T> Lire<T>(HttpResponseMessage reponse, CancellationToken ct)
    {
        switch (reponse.StatusCode)
        {
            case HttpStatusCode.Unauthorized:
                throw new SessionAtelierExpireeException();
            case HttpStatusCode.Forbidden:
                throw new AccesAtelierRefuseException(await Texte(reponse, "Accès refusé.", ct));
            case HttpStatusCode.BadRequest:
                throw new SortieRefuseeException(await Texte(reponse, "Demande refusée par le serveur.", ct));
        }
        reponse.EnsureSuccessStatusCode();
        return await reponse.Content.ReadFromJsonAsync<T>(ct)
               ?? throw new InvalidOperationException("Réponse vide de l'API des sorties de fabrication.");
    }

    private static async Task<string> Texte(HttpResponseMessage reponse, string parDefaut, CancellationToken ct)
    {
        var texte = await reponse.Content.ReadAsStringAsync(ct);
        return string.IsNullOrWhiteSpace(texte) ? parDefaut : texte;
    }
}

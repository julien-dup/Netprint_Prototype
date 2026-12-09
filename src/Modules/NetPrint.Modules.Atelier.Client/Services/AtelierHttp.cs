using NetPrint.Modules.Atelier.Partage;

namespace NetPrint.Modules.Atelier.Client.Services;

// Session de la tablette (IAtelier, socle) : appel à l'API (même origine, cookie de session joint par le navigateur)
internal sealed class AtelierHttp(HttpClient http) : IAtelier
{
    public async Task<SessionAtelier> SessionAsync(CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(AdressesAtelier.Session.TrimStart('/'), ct);
        return await ReponsesAtelier.LireAsync<SessionAtelier>(reponse, ct);
    }

    public async Task<StockReference> StockReferenceAsync(string article, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync($"{AdressesAtelier.Reference.TrimStart('/')}?article={Uri.EscapeDataString(article ?? "")}", ct);
        return await ReponsesAtelier.LireAsync<StockReference>(reponse, ct);
    }

    public async Task<IReadOnlyList<DepotAtelier>> DepotsAsync(CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(AdressesAtelier.Depots.TrimStart('/'), ct);
        return await ReponsesAtelier.LireAsync<List<DepotAtelier>>(reponse, ct);
    }

    public async Task<ArticlesOf> ArticlesOfAsync(string of, string article = "", string indice = "", CancellationToken ct = default)
    {
        var adresse = $"{AdressesAtelier.ArticlesOf.TrimStart('/')}?of={Uri.EscapeDataString(of ?? "")}&article={Uri.EscapeDataString(article ?? "")}&indice={Uri.EscapeDataString(indice ?? "")}";
        using var reponse = await http.GetAsync(adresse, ct);
        return await ReponsesAtelier.LireAsync<ArticlesOf>(reponse, ct);
    }

    public async Task<EmplacementAtelier> EmplacementAsync(string code, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync($"{AdressesAtelier.Emplacement.TrimStart('/')}?code={Uri.EscapeDataString(code ?? "")}", ct);
        return await ReponsesAtelier.LireAsync<EmplacementAtelier>(reponse, ct);
    }
}

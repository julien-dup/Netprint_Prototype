using NetPrint.Modules.Atelier.ProduitsFinis.Partage;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Client.Services;

// Prépa de la version CFP sur la tablette : appel à l'API propre à la version (même origine, cookie de session joint)
internal sealed class PrepaCfpHttp(HttpClient http) : IPrepaCfp
{
    private static string Adresse(string chemin) => (AdressesAtelier.Api + "/produits-finis/cfp" + chemin).TrimStart('/');

    public async Task<PreBlCfp> PreBlAsync(int numero, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse($"/prebl/{numero}"), ct);
        return await ReponsesAtelier.LireAsync<PreBlCfp>(reponse, ct);
    }
}

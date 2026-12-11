using System.Net.Http.Json;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Client.Services;

// Expédition de la version CFP sur la tablette : appels à l'API propre à la version (même origine, cookie de session joint)
internal sealed class ExpeditionCfpHttp(HttpClient http) : IExpeditionCfp
{
    private static string Adresse(string chemin) => (AdressesAtelier.Api + "/produits-finis/cfp" + chemin).TrimStart('/');

    public async Task<PreBlCfp> PreBlAsync(int numero, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse($"/prebl/{numero}"), ct);
        return await ReponsesAtelier.LireAsync<PreBlCfp>(reponse, ct);
    }

    public async Task<PaletteExpeditionCfp> PaletteExpeditionAsync(int preBl, string palette, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse($"/palette-expedition?prebl={preBl}&code={Uri.EscapeDataString(palette ?? "")}"), ct);
        return await ReponsesAtelier.LireAsync<PaletteExpeditionCfp>(reponse, ct);
    }

    public async Task<UniteAtelier> ControlerPickingAsync(ControlePickingCfp controle, CancellationToken ct = default)
    {
        using var reponse = await http.PostAsJsonAsync(Adresse("/picking/controle"), controle, ct);
        return await ReponsesAtelier.LireAsync<UniteAtelier>(reponse, ct);
    }

    public async Task<OperationAtelier> PickerAsync(PickingCfp picking, CancellationToken ct = default)
    {
        using var reponse = await http.PostAsJsonAsync(Adresse("/picking"), picking, ct);
        return await ReponsesAtelier.LireAsync<OperationAtelier>(reponse, ct);
    }
}

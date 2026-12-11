using System.Net.Http.Json;
using NetPrint.Modules.Atelier.StocksArticles.Partage;

namespace NetPrint.Modules.Atelier.StocksArticles.Client.Services;

// Service de la famille Stocks articles sur la tablette : appels à l'API de la famille (même origine, cookie de session joint
// par le navigateur) ; réponses traduites par ReponsesAtelier (socle).
internal sealed class StocksArticlesHttp(HttpClient http) : IStocksArticles
{
    private static string Adresse(string chemin) => (AdressesStocksArticles.Api + chemin).TrimStart('/');

    public async Task<FicheUnite> FicheUniteAsync(string sscc, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse($"/unite?sscc={Uri.EscapeDataString(sscc ?? "")}"), ct);
        return await ReponsesAtelier.LireAsync<FicheUnite>(reponse, ct);
    }

    public async Task<string> ReediterEtiquetteAsync(string sscc, CancellationToken ct = default)
    {
        using var reponse = await http.PostAsJsonAsync(Adresse("/etiquette"), new ReeditionEtiquette(sscc), ct);
        return await ReponsesAtelier.LireAsync<string>(reponse, ct);
    }

    public async Task<ContenuEmplacement> ContenuEmplacementAsync(string emplacement, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse($"/emplacement?code={Uri.EscapeDataString(emplacement ?? "")}"), ct);
        return await ReponsesAtelier.LireAsync<ContenuEmplacement>(reponse, ct);
    }

    public async Task<ContexteDeclaration> ContexteDeclarationAsync(CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse("/declaration/contexte"), ct);
        return await ReponsesAtelier.LireAsync<ContexteDeclaration>(reponse, ct);
    }

    public async Task<IReadOnlyList<UniteAtelier>> ControlerDeclarationAsync(ControleDeclaration controle, CancellationToken ct = default)
    {
        using var reponse = await http.PostAsJsonAsync(Adresse("/declaration/controle"), controle, ct);
        return await ReponsesAtelier.LireAsync<List<UniteAtelier>>(reponse, ct);
    }

    public async Task<DeclarationStocksFaite> DeclarerFabricationAsync(DeclarationStocks declaration, CancellationToken ct = default)
    {
        using var reponse = await http.PostAsJsonAsync(Adresse("/declaration"), declaration, ct);
        return await ReponsesAtelier.LireAsync<DeclarationStocksFaite>(reponse, ct);
    }

    public async Task<IReadOnlyList<UniteAtelier>> ControlerMouvementAsync(ControleMouvement controle, CancellationToken ct = default)
    {
        using var reponse = await http.PostAsJsonAsync(Adresse("/mouvement/controle"), controle, ct);
        return await ReponsesAtelier.LireAsync<List<UniteAtelier>>(reponse, ct);
    }

    public async Task<OperationStocks> ValiderMouvementAsync(MouvementStocks mouvement, CancellationToken ct = default)
    {
        using var reponse = await http.PostAsJsonAsync(Adresse("/mouvement"), mouvement, ct);
        return await ReponsesAtelier.LireAsync<OperationStocks>(reponse, ct);
    }

    public async Task<IReadOnlyList<UniteAtelier>> UnitesEmplacementAsync(string emplacement, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse($"/emplacement/unites?code={Uri.EscapeDataString(emplacement ?? "")}"), ct);
        return await ReponsesAtelier.LireAsync<List<UniteAtelier>>(reponse, ct);
    }

    public async Task<OperationStocks> TransfererEmplacementAsync(TransfertEmplacementStocks transfert, CancellationToken ct = default)
    {
        using var reponse = await http.PostAsJsonAsync(Adresse("/transfert-emplacement"), transfert, ct);
        return await ReponsesAtelier.LireAsync<OperationStocks>(reponse, ct);
    }

    public async Task<OprStocks> OprAsync(int opr, string article = "", CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse($"/opr?numero={opr}&article={Uri.EscapeDataString(article ?? "")}"), ct);
        return await ReponsesAtelier.LireAsync<OprStocks>(reponse, ct);
    }

    public async Task<IReadOnlyList<StockArticleStocks>> StockArticleAsync(string article, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse($"/opr/stock?article={Uri.EscapeDataString(article ?? "")}"), ct);
        return await ReponsesAtelier.LireAsync<List<StockArticleStocks>>(reponse, ct);
    }

    public async Task<IReadOnlyList<UniteAtelier>> ControlerPrepaAsync(ControlePrepa controle, CancellationToken ct = default)
    {
        using var reponse = await http.PostAsJsonAsync(Adresse("/opr/controle"), controle, ct);
        return await ReponsesAtelier.LireAsync<List<UniteAtelier>>(reponse, ct);
    }

    public async Task<OperationStocks> PreparerAsync(PrepaStocks prepa, CancellationToken ct = default)
    {
        using var reponse = await http.PostAsJsonAsync(Adresse("/opr/prepa"), prepa, ct);
        return await ReponsesAtelier.LireAsync<OperationStocks>(reponse, ct);
    }

    public async Task<ConditionnementOpr> ConditionnementAsync(int opr, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse($"/cartons?opr={opr}"), ct);
        return await ReponsesAtelier.LireAsync<ConditionnementOpr>(reponse, ct);
    }

    public async Task<ContenuCarton> ContenuCartonAsync(string code, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse($"/carton?code={Uri.EscapeDataString(code ?? "")}"), ct);
        return await ReponsesAtelier.LireAsync<ContenuCarton>(reponse, ct);
    }

    public Task<OperationStocks> NouveauCartonAsync(int opr, int matiere = 0, CancellationToken ct = default) =>
        OperationAsync("/carton/nouveau", new NouveauCarton(opr, matiere), ct);

    public async Task<IReadOnlyList<TypeCarton>> TypesCartonAsync(CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse("/cartons/types"), ct);
        return await ReponsesAtelier.LireAsync<List<TypeCarton>>(reponse, ct);
    }

    public Task<OperationStocks> CloturerOprAsync(ClotureOpr cloture, CancellationToken ct = default) =>
        OperationAsync("/opr/cloture", cloture, ct);

    public async Task<decimal> PoidsCartonAsync(CartonOpr carton, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse($"/carton/poids?opr={carton.Opr}&carton={carton.Carton}"), ct);
        return await ReponsesAtelier.LireAsync<decimal>(reponse, ct);
    }

    public async Task<IReadOnlyList<UniteAtelier>> ControlerCartonAsync(UnitesCarton unites, CancellationToken ct = default)
    {
        using var reponse = await http.PostAsJsonAsync(Adresse("/carton/controle"), unites, ct);
        return await ReponsesAtelier.LireAsync<List<UniteAtelier>>(reponse, ct);
    }

    public Task<OperationStocks> AjouterUnitesAsync(UnitesCarton unites, CancellationToken ct = default) =>
        OperationAsync("/carton/ajout", unites, ct);

    public Task<OperationStocks> RetirerUnitesAsync(UnitesCarton unites, CancellationToken ct = default) =>
        OperationAsync("/carton/retrait", unites, ct);

    public Task<OperationStocks> SupprimerCartonAsync(CartonOpr carton, CancellationToken ct = default) =>
        OperationAsync("/carton/suppression", carton, ct);

    public Task<OperationStocks> CloturerCartonAsync(ClotureCarton cloture, CancellationToken ct = default) =>
        OperationAsync("/carton/cloture", cloture, ct);

    public Task<OperationStocks> OuvrirCartonAsync(CartonOpr carton, CancellationToken ct = default) =>
        OperationAsync("/carton/ouverture", carton, ct);

    public Task<OperationStocks> EditerEtiquetteCartonAsync(CartonOpr carton, CancellationToken ct = default) =>
        OperationAsync("/carton/etiquette", carton, ct);

    public async Task<IReadOnlyList<UniteAtelier>> ControlerSortieAsync(SortieStocks sortie, CancellationToken ct = default)
    {
        using var reponse = await http.PostAsJsonAsync(Adresse("/sortie/controle"), sortie, ct);
        return await ReponsesAtelier.LireAsync<List<UniteAtelier>>(reponse, ct);
    }

    public Task<OperationStocks> SortirAsync(SortieStocks sortie, CancellationToken ct = default) => OperationAsync("/sortie", sortie, ct);

    public async Task<EmplacementAtelier> ControlerInventaireAsync(int inventaire, string emplacement, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse($"/inventaire?numero={inventaire}&emplacement={Uri.EscapeDataString(emplacement ?? "")}"), ct);
        return await ReponsesAtelier.LireAsync<EmplacementAtelier>(reponse, ct);
    }

    public Task<OperationStocks> PointerAsync(PointageInventaire pointage, CancellationToken ct = default) =>
        OperationAsync("/inventaire/pointage", pointage, ct);

    private async Task<OperationStocks> OperationAsync<T>(string chemin, T demande, CancellationToken ct)
    {
        using var reponse = await http.PostAsJsonAsync(Adresse(chemin), demande, ct);
        return await ReponsesAtelier.LireAsync<OperationStocks>(reponse, ct);
    }
}

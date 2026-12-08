using System.Net;
using System.Net.Http.Json;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Client.Services;

// Service de la tablette : appels à l'API du module (même origine, cookie de session joint par le navigateur).
// 401 = pas ou plus de session (retour à la connexion de l'atelier) ; 403 = droit refusé ; 400 = refus métier
// (RefusApi : message et SSCC en cause).
internal sealed class AtelierHttp(HttpClient http) : IAtelier, IProduitsFinis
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

    public async Task<EmplacementAtelier> EmplacementAsync(string code, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse($"/stock/emplacement?code={Uri.EscapeDataString(code ?? "")}"), ct);
        return await Lire<EmplacementAtelier>(reponse, ct);
    }

    public async Task<IReadOnlyList<DepotAtelier>> DepotsAsync(CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse("/stock/depots"), ct);
        return await Lire<List<DepotAtelier>>(reponse, ct);
    }

    public async Task<ArticlesOf> ArticlesOfAsync(string of, string article = "", string indice = "", CancellationToken ct = default)
    {
        var adresse = $"/stock/of?of={Uri.EscapeDataString(of ?? "")}&article={Uri.EscapeDataString(article ?? "")}&indice={Uri.EscapeDataString(indice ?? "")}";
        using var reponse = await http.GetAsync(Adresse(adresse), ct);
        return await Lire<ArticlesOf>(reponse, ct);
    }

    public Task<OperationAtelier> StockerAsync(MouvementEmplacement mouvement, CancellationToken ct = default) =>
        PosterAsync<OperationAtelier>("/stock/stockage", mouvement, ct);

    public Task<OperationAtelier> TransfererEmplacementAsync(MouvementEmplacement mouvement, CancellationToken ct = default) =>
        PosterAsync<OperationAtelier>("/stock/rangement", mouvement, ct);

    public Task<OperationAtelier> TransfererDepotDetailAsync(TransfertDepotDetail transfert, CancellationToken ct = default) =>
        PosterAsync<OperationAtelier>("/stock/transfert-detail", transfert, ct);

    public Task<OperationAtelier> TransfererDepotGlobalAsync(TransfertDepotGlobal transfert, CancellationToken ct = default) =>
        PosterAsync<OperationAtelier>("/stock/transfert-global", transfert, ct);

    public Task<OperationAtelier> EntreeSimpleAsync(EntreeSimple entree, CancellationToken ct = default) =>
        PosterAsync<OperationAtelier>("/stock/entree-simple", entree, ct);

    public async Task<IReadOnlyList<EmplacementAtelier>> EmplacementsTransitAsync(CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse("/kimmel/transit"), ct);
        return await Lire<List<EmplacementAtelier>>(reponse, ct);
    }

    public Task<OperationAtelier> EnvoyerKimmelAsync(MouvementEmplacement mouvement, CancellationToken ct = default) =>
        PosterAsync<OperationAtelier>("/kimmel/envoi", mouvement, ct);

    public Task<OperationAtelier> RecevoirKimmelAsync(ReceptionKimmel reception, CancellationToken ct = default) =>
        PosterAsync<OperationAtelier>("/kimmel/reception", reception, ct);

    public Task<OperationAtelier> FusionnerPalettesAsync(FusionPalettes fusion, CancellationToken ct = default) =>
        PosterAsync<OperationAtelier>("/palettes/fusion", fusion, ct);

    public Task<OperationAtelier> CreerPaletteGroupeeAsync(CancellationToken ct = default) =>
        PosterAsync<OperationAtelier>("/palettes/groupee", new { }, ct);

    public Task<OperationAtelier> GrouperAsync(Groupage groupage, CancellationToken ct = default) =>
        PosterAsync<OperationAtelier>("/palettes/grouper", groupage, ct);

    public Task<OperationAtelier> DegrouperAsync(Groupage groupage, CancellationToken ct = default) =>
        PosterAsync<OperationAtelier>("/palettes/degrouper", groupage, ct);

    public Task<OperationAtelier> PreleverAsync(Prelevement prelevement, CancellationToken ct = default) =>
        PosterAsync<OperationAtelier>("/palettes/prelevement", prelevement, ct);

    public async Task<PreBl> PreBlAsync(int numero, CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(Adresse($"/prebl/{numero}"), ct);
        return await Lire<PreBl>(reponse, ct);
    }

    public Task<OperationAtelier> PointerPreBlAsync(PointagePreBl pointage, CancellationToken ct = default) =>
        PosterAsync<OperationAtelier>("/prebl/pointage", pointage, ct);

    public Task<OperationAtelier> DepointerPreBlAsync(PointagePreBl pointage, CancellationToken ct = default) =>
        PosterAsync<OperationAtelier>("/prebl/depointage", pointage, ct);

    public Task<OperationAtelier> PickingPreBlAsync(PickingPreBl picking, CancellationToken ct = default) =>
        PosterAsync<OperationAtelier>("/prebl/picking", picking, ct);

    public Task<OperationAtelier> ChargerPreBlAsync(ChargementPreBl chargement, CancellationToken ct = default) =>
        PosterAsync<OperationAtelier>("/prebl/chargement", chargement, ct);

    public Task<string> EditerFicheExpeditionAsync(FicheExpedition fiche, CancellationToken ct = default) =>
        PosterAsync<string>("/prebl/fiche", fiche, ct);

    private async Task<T> PosterAsync<T>(string chemin, object demande, CancellationToken ct)
    {
        using var reponse = await http.PostAsync(Adresse(chemin), JsonContent.Create(demande, demande.GetType()), ct);
        return await Lire<T>(reponse, ct);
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

using NetPrint.Modules.Atelier.Partage;
using NetPrint.Modules.Atelier.StocksArticles.Partage;

namespace NetPrint.Parcours.Atelier;

// Parcours de la tablette « Stocks articles » (version STOCKSARTICLES, société 8 : lots SA1 à SA6), en portrait. Lecture seule : le
// menu et ses fonctions s'ouvrent, les refus du serveur s'affichent, « Changer d'application » ramène au choix.
[Collection(CollectionTabletteStocks.Nom)]
public class StocksArticlesTests(TabletteStocksArticles tablette)
{
    private const string Inexistant = "ZZPARCOURS";

    [FactStocksArticles]
    public async Task Chaque_fonction_du_menu_s_ouvre_en_portrait_sans_erreur()
    {
        await using var t = await tablette.OuvrirAsync();
        await t.AllerAsync(AdressesStocksArticles.Menu);
        Assert.Empty(await t.DefautsAsync());
        var adresses = new List<string>();
        foreach (var lien in await t.Page.Locator("nav.menu-atelier a.fonction-atelier").AllAsync())
            adresses.Add(await lien.GetAttributeAsync("href") ?? "");
        Assert.True(adresses.Count > 0, "Aucune fonction livrée n'est autorisée au compte d'essai (droits AUTO_* de USERS_TAB).");
        var defauts = new List<string>();
        foreach (var adresse in adresses)
        {
            t.ViderIncidents();
            await t.AllerAsync(adresse);
            defauts.AddRange((await t.DefautsAsync()).Select(d => $"{adresse} : {d}"));
        }
        Assert.True(defauts.Count == 0, string.Join(Environment.NewLine, defauts));
    }

    [FactStocksArticles]
    public async Task Les_refus_du_serveur_s_affichent()
    {
        (string Adresse, string Zone, string Saisie, string Attendu)[] cas =
        [
            (AdressesStocksArticles.InformationsUnite, "Unité", Inexistant, "Unité inexistante"),
            (AdressesStocksArticles.ConsultationReference, "Référence", Inexistant, "Article inexistant"),
            (AdressesStocksArticles.ConsultationEmplacement, "Emplacement", "ZZZZ", "Emplacement vide"),
        ];
        await using var t = await tablette.OuvrirAsync();
        var ecarts = new List<string>();
        foreach (var (adresse, zone, saisie, attendu) in cas)
        {
            t.ViderIncidents();
            await t.AllerAsync(adresse);
            await t.ScannerAsync(zone, saisie);
            var message = await t.ErreurAsync();
            if (!message.Contains(attendu, StringComparison.OrdinalIgnoreCase))
                ecarts.Add($"{adresse} : « {message} » au lieu de « {attendu} »");
            ecarts.AddRange((await t.DefautsAsync()).Select(d => $"{adresse} : {d}"));
        }
        Assert.True(ecarts.Count == 0, string.Join(Environment.NewLine, ecarts));
    }

    // Déclaration de fabrication (lot SA2) : un OF inexistant est refusé par le serveur dès l'écran 1, sans rien écrire
    [FactStocksArticles]
    public async Task La_declaration_refuse_un_of_inexistant()
    {
        await using var t = await tablette.OuvrirAsync();
        await t.AllerAsync(AdressesStocksArticles.Menu);
        if (await t.Page.Locator("nav.menu-atelier a.fonction-atelier[href$='stocks-articles/declaration']").CountAsync() == 0)
            return;   // compte d'essai sans AUTO_DECLARATION_FAB
        t.ViderIncidents();
        await t.AllerAsync(AdressesStocksArticles.Declaration);
        // dépôt : celui proposé par défaut, sinon le premier de la liste (chargée par le serveur)
        var depot = t.Page.Locator("select[aria-label='Dépôt']");
        await depot.Locator("option").Nth(1).WaitForAsync(new() { State = Microsoft.Playwright.WaitForSelectorState.Attached, Timeout = 30_000 });
        if (await depot.InputValueAsync() == "0") await depot.SelectOptionAsync(new Microsoft.Playwright.SelectOptionValue { Index = 1 });
        await t.ScannerAsync("OF (n° et clé)", "99999Z");
        var message = await t.ErreurAsync();
        Assert.True(message.Contains("Dossier non trouvé", StringComparison.OrdinalIgnoreCase), $"« {message} » au lieu de « Dossier non trouvé »");
        Assert.Empty(await t.DefautsAsync());
    }

    // Mises en stock et transferts (lot SA3) : un emplacement inexistant est refusé dès l'écran 1, sans rien écrire (8 caractères :
    // pas de contrôle automatique à la saisie). Fonctions non autorisées au compte d'essai : passées.
    [FactStocksArticles]
    public async Task Les_mouvements_refusent_un_emplacement_inexistant()
    {
        const string Absent = "ZZPARCOU";
        await using var t = await tablette.OuvrirAsync();
        await t.AllerAsync(AdressesStocksArticles.Menu);
        var ecarts = new List<string>();
        foreach (var adresse in new[]
                 {
                     AdressesStocksArticles.MiseEnStock, AdressesStocksArticles.MiseEnStockSurplus, AdressesStocksArticles.TransfertSurplus,
                     AdressesStocksArticles.TransfertEmplacement,
                 })
        {
            await t.AllerAsync(AdressesStocksArticles.Menu);
            if (await t.Page.Locator($"nav.menu-atelier a.fonction-atelier[href$='{adresse.TrimStart('/')}']").CountAsync() == 0) continue;
            t.ViderIncidents();
            await t.AllerAsync(adresse);
            if (adresse == AdressesStocksArticles.TransfertEmplacement)
            {
                await t.Page.Locator("input[aria-label=\"Emplacement d'origine\"]").FillAsync(Absent);
                await t.Page.Locator("input[aria-label='Emplacement de destination']").FillAsync("ZZPARCOV");
                await t.Page.Locator("form button[type=submit]").ClickAsync();
            }
            else
                await t.ScannerAsync("Emplacement de destination", Absent);
            var message = await t.ErreurAsync();
            if (!message.Contains("inexistant", StringComparison.OrdinalIgnoreCase))
                ecarts.Add($"{adresse} : « {message} » au lieu de « Emplacement {Absent} inexistant. »");
            ecarts.AddRange((await t.DefautsAsync()).Select(d => $"{adresse} : {d}"));
        }
        Assert.True(ecarts.Count == 0, string.Join(Environment.NewLine, ecarts));
    }

    // Sortie de stock - prépa (lot SA4) : un OPR inexistant est refusé dès l'écran 1, sans rien écrire
    [FactStocksArticles]
    public async Task La_prepa_refuse_un_opr_inexistant()
    {
        await using var t = await tablette.OuvrirAsync();
        await t.AllerAsync(AdressesStocksArticles.Menu);
        if (await t.Page.Locator("nav.menu-atelier a.fonction-atelier[href$='stocks-articles/prepa']").CountAsync() == 0)
            return;   // compte d'essai sans AUTO_SORTIE_PREPA
        t.ViderIncidents();
        await t.AllerAsync(AdressesStocksArticles.Prepa);
        await t.ScannerAsync("OPR", "9999999");
        var message = await t.ErreurAsync();
        Assert.True(message.Contains("OPR non trouvé", StringComparison.OrdinalIgnoreCase), $"« {message} » au lieu de « OPR non trouvé »");
        Assert.Empty(await t.DefautsAsync());
    }

    // Conditionnement (lot SA5) : OPR inexistant (fonction 7) et carton inexistant (fonction 8) refusés, sans rien écrire
    [FactStocksArticles]
    public async Task Le_conditionnement_refuse_un_opr_et_un_carton_inexistants()
    {
        await using var t = await tablette.OuvrirAsync();
        await t.AllerAsync(AdressesStocksArticles.Menu);
        if (await t.Page.Locator("nav.menu-atelier a.fonction-atelier[href$='stocks-articles/conditionner']").CountAsync() == 0)
            return;   // compte d'essai sans AUTO_CONDITIONNEMENT
        var ecarts = new List<string>();
        foreach (var (adresse, zone, saisie, attendu) in new[]
                 {
                     (AdressesStocksArticles.Conditionner, "OPR", "99999", "OPR non trouvé"),
                     (AdressesStocksArticles.ContenuCarton, "Carton", "999999999", "OPR non trouvé"),
                 })
        {
            t.ViderIncidents();
            await t.AllerAsync(adresse);
            await t.ScannerAsync(zone, saisie);
            var message = await t.ErreurAsync();
            if (!message.Contains(attendu, StringComparison.OrdinalIgnoreCase))
                ecarts.Add($"{adresse} : « {message} » au lieu de « {attendu} »");
            ecarts.AddRange((await t.DefautsAsync()).Select(d => $"{adresse} : {d}"));
        }
        Assert.True(ecarts.Count == 0, string.Join(Environment.NewLine, ecarts));
    }

    // Sortie destruction et inventaire SSCC (lot SA6) : unité inexistante (fonction 12) et inventaire inexistant (fonction 13)
    // refusés, sans rien écrire
    [FactStocksArticles]
    public async Task La_sortie_et_l_inventaire_refusent_l_inexistant()
    {
        await using var t = await tablette.OuvrirAsync();
        await t.AllerAsync(AdressesStocksArticles.Menu);
        var ecarts = new List<string>();
        if (await t.Page.Locator("nav.menu-atelier a.fonction-atelier[href$='stocks-articles/sortie']").CountAsync() > 0)
        {
            t.ViderIncidents();
            await t.AllerAsync(AdressesStocksArticles.Sortie);
            await t.ScannerAsync("Unité 1", Inexistant);
            var message = await t.ErreurAsync();
            if (!message.Contains("n'existe pas", StringComparison.OrdinalIgnoreCase)) ecarts.Add($"Sortie : « {message} »");
            ecarts.AddRange((await t.DefautsAsync()).Select(d => $"Sortie : {d}"));
        }
        await t.AllerAsync(AdressesStocksArticles.Menu);
        if (await t.Page.Locator("nav.menu-atelier a.fonction-atelier[href$='stocks-articles/inventaire']").CountAsync() > 0)
        {
            t.ViderIncidents();
            await t.AllerAsync(AdressesStocksArticles.Inventaire);
            await t.Page.Locator("input[aria-label='Inventaire']").FillAsync("999999999");
            await t.Page.Locator("input[aria-label='Emplacement']").FillAsync("ZZPARCOU");
            await t.Page.Locator("form button[type=submit]").ClickAsync();
            var message = await t.ErreurAsync();
            if (!message.Contains("Inventaire non trouvé", StringComparison.OrdinalIgnoreCase)) ecarts.Add($"Inventaire : « {message} »");
            ecarts.AddRange((await t.DefautsAsync()).Select(d => $"Inventaire : {d}"));
        }
        Assert.True(ecarts.Count == 0, string.Join(Environment.NewLine, ecarts));
    }

    // Compte à plusieurs applications : « Changer d'application » ramène à l'écran de choix (page du serveur)
    [FactStocksArticles]
    public async Task Changer_d_application_ramene_au_choix()
    {
        await using var t = await tablette.OuvrirAsync();
        await t.AllerAsync(AdressesStocksArticles.Menu);
        var bouton = t.Page.GetByRole(Microsoft.Playwright.AriaRole.Button, new() { Name = "Changer d'application" });
        if (await bouton.CountAsync() == 0) return;   // compte d'essai à une seule application
        await bouton.ClickAsync();
        await t.Page.WaitForURLAsync(u => new Uri(u).AbsolutePath.TrimEnd('/').EndsWith(AdressesAtelier.Choix, StringComparison.OrdinalIgnoreCase));
        Assert.True(await t.Page.Locator("form input[name=code][value='STOCKSARTICLES']").CountAsync() == 1);
    }
}

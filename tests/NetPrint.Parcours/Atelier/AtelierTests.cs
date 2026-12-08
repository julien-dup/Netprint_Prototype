using Microsoft.Playwright;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;

namespace NetPrint.Parcours.Atelier;

// Parcours de la tablette « Produits finis » (module Atelier, client WebAssembly), en portrait. Lecture seule : les écrans
// s'ouvrent, les refus du serveur s'affichent, la session ne sort pas de la tablette ; aucune validation n'est faite (elles
// écriraient dans le stock de NP11F). Données d'essai facultatives : LISEZMOI.md.
[Collection(CollectionTablette.Nom)]
public class AtelierTests(TabletteAtelier tablette)
{
    // Valeurs qui n'existent pas dans la base : refus attendus
    private const string Inexistant = "ZZPARCOURS";

    [FactAtelier]
    public async Task Un_mauvais_mot_de_passe_est_refuse()
    {
        await using var contexte = await tablette.OuvrirSansSessionAsync();
        var page = await contexte.NewPageAsync();
        var refus = await TabletteAtelier.ConnecterAsync(page, EnvironnementAtelier.Login, "parcours-mot-de-passe-faux", EnvironnementAtelier.Societe);
        Assert.NotNull(refus);
    }

    [FactAtelier]
    public async Task Chaque_fonction_du_menu_s_ouvre_en_portrait_sans_erreur()
    {
        await using var t = await tablette.OuvrirAsync();
        await t.AllerAsync(AdressesProduitsFinis.Menu);
        Assert.Empty(await t.DefautsAsync());

        var fonctions = new List<(string Libelle, string Adresse)>();
        foreach (var lien in await t.Page.Locator("nav.menu-atelier a.fonction-atelier").AllAsync())
            fonctions.Add(((await lien.InnerTextAsync()).Trim(), await lien.GetAttributeAsync("href") ?? ""));
        Assert.True(fonctions.Count > 0, "Aucune fonction livrée n'est autorisée au compte d'essai (droits AUTO_* de USERS_TAB).");

        // Le dernier bouton du menu s'atteint en faisant défiler l'écran (recette du 07/12 : pas d'ascenseur, fonctions du bas
        // inaccessibles), puis s'ouvre au toucher
        // (molette, comme le doigt : un défilement par programme passerait même sans ascenseur)
        var dernier = t.Page.Locator("nav.menu-atelier .fonction-atelier").Last;
        await t.Page.Mouse.MoveAsync(TabletteAtelier.Largeur / 2, TabletteAtelier.Hauteur / 2);
        await t.Page.Mouse.WheelAsync(0, 10_000);
        await t.Page.WaitForTimeoutAsync(500);
        Assert.True(await t.Page.EvaluateAsync<bool>(
                "e => { const r = e.getBoundingClientRect(); return r.bottom <= window.innerHeight && r.top >= 0; }",
                await dernier.ElementHandleAsync()),
            "Le dernier bouton du menu reste hors de l'écran : pas d'ascenseur vertical.");
        var derniereFonction = t.Page.Locator("nav.menu-atelier a.fonction-atelier").Last;
        await derniereFonction.TapAsync();
        await t.Page.Locator("main.corps-atelier h1.titre-fonction").WaitForAsync();

        var ecarts = new List<string>();
        foreach (var (libelle, adresse) in fonctions)
        {
            t.ViderIncidents();
            await t.AllerAsync(adresse);
            var titre = t.Page.Locator("main.corps-atelier h1.titre-fonction");
            if (await titre.CountAsync() == 0)
            {
                ecarts.Add($"{libelle} ({adresse}) : pas de titre d'écran");
                continue;
            }
            ecarts.AddRange((await t.DefautsAsync()).Select(d => $"{libelle} ({adresse}) : {d}"));
            // Bouton du menu et titre de l'écran : même fonction
            if (!string.Equals((await titre.InnerTextAsync()).Trim(), libelle, StringComparison.OrdinalIgnoreCase)
                && libelle != "Informations unité" && libelle != "Reconditionnement/Groupage" && libelle != "Rangement Kimmel")
                ecarts.Add($"{libelle} ({adresse}) : titre « {(await titre.InnerTextAsync()).Trim()} »");
        }
        Assert.True(ecarts.Count == 0, string.Join(Environment.NewLine, ecarts));
    }

    [FactAtelier]
    public async Task Une_session_d_atelier_ne_sort_pas_de_la_tablette()
    {
        await using var t = await tablette.OuvrirAsync();
        // Accueil du bureau : renvoyé au menu de la tablette
        await t.Page.GotoAsync("");
        await t.Page.WaitForURLAsync(u => new Uri(u).AbsolutePath.TrimEnd('/').EndsWith(AdressesProduitsFinis.Menu, StringComparison.OrdinalIgnoreCase));
        // API du bureau : refusée
        var reponse = await t.Page.APIRequest.GetAsync("api/ventes/devis");
        Assert.Equal(403, reponse.Status);
        // API de la tablette : servie
        var session = await t.Page.APIRequest.GetAsync(AdressesAtelier.Session.TrimStart('/'));
        Assert.Equal(200, session.Status);
    }

    // Refus du serveur affichés tels quels, comme les messages du terminal ; seulement pour les fonctions du compte d'essai
    [FactAtelier]
    public async Task Les_refus_du_serveur_s_affichent()
    {
        (string Adresse, string Zone, string Saisie, string Attendu)[] cas =
        [
            (AdressesProduitsFinis.InformationsUnite, "Unité", Inexistant, "Unité inexistante"),
            (AdressesProduitsFinis.DeclarationFabrication, "Unité", Inexistant, "n'existe pas"),
            (AdressesProduitsFinis.ConsultationReference, "Référence", Inexistant, "Article inexistant"),
            (AdressesProduitsFinis.ConsultationEmplacement, "Emplacement", "ZZZZ", "Emplacement vide"),
            (AdressesProduitsFinis.Stockage, "Emplacement de destination", "ZZZZ", "inexistant"),
        ];
        await using var t = await tablette.OuvrirAsync();
        await t.AllerAsync(AdressesProduitsFinis.Menu);
        var autorisees = new List<string>();
        foreach (var lien in await t.Page.Locator("nav.menu-atelier a.fonction-atelier").AllAsync())
            autorisees.Add(await lien.GetAttributeAsync("href") ?? "");

        var ecarts = new List<string>();
        var joues = 0;
        foreach (var (adresse, zone, saisie, attendu) in cas.Where(c => autorisees.Contains(c.Adresse)))
        {
            t.ViderIncidents();
            await t.AllerAsync(adresse);
            await t.ScannerAsync(zone, saisie);
            var message = await t.ErreurAsync();
            if (!message.Contains(attendu, StringComparison.OrdinalIgnoreCase))
                ecarts.Add($"{adresse} : « {message} » au lieu de « {attendu} »");
            ecarts.AddRange((await t.DefautsAsync()).Select(d => $"{adresse} : {d}"));
            joues++;
        }
        Assert.True(joues > 0, "Aucune des fonctions contrôlées n'est autorisée au compte d'essai.");
        Assert.True(ecarts.Count == 0, string.Join(Environment.NewLine, ecarts));
    }

    [FactAtelierDonnee("NETPRINT_PARCOURS_ATELIER_SSCC")]
    public async Task Fiche_d_une_unite()
    {
        var sscc = EnvironnementAtelier.Sscc!;
        await using var t = await tablette.OuvrirAsync();
        await t.AllerAsync($"{AdressesProduitsFinis.InformationsUnite}?sscc={Uri.EscapeDataString(sscc)}");
        var fiche = t.Page.Locator("dl.fiche-unite, ul.liste-unites").First;
        await fiche.WaitForAsync();
        Assert.Contains(sscc.TrimStart('0'), await t.Page.InnerTextAsync("main.corps-atelier"));
        Assert.Empty(await t.DefautsAsync());
    }

    [FactAtelierDonnee("NETPRINT_PARCOURS_ATELIER_EMPLACEMENT")]
    public async Task Contenu_d_un_emplacement()
    {
        await using var t = await tablette.OuvrirAsync();
        await t.AllerAsync(AdressesProduitsFinis.ConsultationEmplacement);
        await t.ScannerAsync("Emplacement", EnvironnementAtelier.Emplacement!);
        var unites = t.Page.Locator("ul.liste-unites li");
        await unites.First.WaitForAsync();
        Assert.True(await unites.CountAsync() > 0);
        // Une unité touchée ouvre sa fiche
        await unites.First.Locator("button").ClickAsync();
        await t.Page.Locator("dl.fiche-unite, ul.liste-unites").First.WaitForAsync();
        Assert.Contains(AdressesProduitsFinis.InformationsUnite, t.Page.Url);
        Assert.Empty(await t.DefautsAsync());
    }

    [FactAtelierDonnee("NETPRINT_PARCOURS_ATELIER_REFERENCE")]
    public async Task Stock_d_une_reference()
    {
        await using var t = await tablette.OuvrirAsync();
        await t.AllerAsync(AdressesProduitsFinis.ConsultationReference);
        await t.ScannerAsync("Référence", EnvironnementAtelier.Reference!);
        var lignes = t.Page.Locator("ul.liste-unites li");
        await lignes.First.WaitForAsync();
        Assert.Contains("Total", await t.Page.InnerTextAsync("main.corps-atelier"));
        // Une ligne de stock touchée montre ses unités
        await lignes.First.Locator("button").ClickAsync();
        await t.Page.GetByText("← Toutes les lignes").WaitForAsync();
        Assert.Empty(await t.DefautsAsync());
    }

    [FactAtelierDonnee("NETPRINT_PARCOURS_ATELIER_PREBL")]
    public async Task Palettes_d_un_pre_bl()
    {
        await using var t = await tablette.OuvrirAsync();
        await t.AllerAsync(AdressesProduitsFinis.Prepa);
        await t.ScannerAsync("N° pré-BL", EnvironnementAtelier.PreBl!);
        await t.Page.Locator("ul.liste-unites li").First.WaitForAsync();
        Assert.Contains($"Pré-BL {EnvironnementAtelier.PreBl!.TrimStart('0')}", await t.Page.InnerTextAsync("main.corps-atelier"));
        Assert.Empty(await t.DefautsAsync());
    }
}

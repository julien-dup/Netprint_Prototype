using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Ecrans.Commandes;
using NetPrint.Socle;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Fenêtres de l'import Excel d'une commande : choix du modèle et du fichier, aperçu (lignes, anomalies, cellules en cause),
// avertissements à accepter, import ; paramétrage d'un modèle (colonnes en lettres)
public sealed class FenetresImportExcelTests : ContexteEcran
{
    private static readonly CleCommande Cle = new(1060, "1");
    private readonly IImportCommande import = Substitute.For<IImportCommande>();

    private static readonly ModeleImport Modele = new()
    {
        Id = 7, Nom = "OXADIS 1", Type = TypeImport.Detail, Generation = GenerationLignes.ALaDemandeEtAppels, LigneTitres = 1, PremiereLigne = 2,
        Colonnes = new ColonnesImport { Article = 1, Quantite = 2, DateLivraison = 3, Prix = 4, NumeroAppel = 5 },
    };

    private static readonly IReadOnlyList<IReadOnlyList<string>> Feuille =
        [["Article", "Qté", "Date", "Prix", "Appel"], ["A001", "1000", "20/11/2026", "92", "APP1"], ["A001", "beaucoup", "21/11/2026", "92", "APP2"]];

    public FenetresImportExcelTests()
    {
        Services.AddSingleton(import);
        import.ModelesAsync(Cle, Arg.Any<CancellationToken>()).Returns(new ModelesImport([Modele]));
    }

    private static IElement Bouton<T>(IRenderedComponent<T> f, string texte) where T : IComponent =>
        f.FindAll("button").Single(b => b.TextContent.Trim().Contains(texte, StringComparison.Ordinal));

    private IRenderedComponent<FenetreImportExcel> Fenetre(List<bool> fermetures) =>
        Render<FenetreImportExcel>(p => p.Add(x => x.Commande, Cle).Add(x => x.Client, "411100 376").Add(x => x.OnFermer, b => fermetures.Add(b)));

    private void Deposer(IRenderedComponent<FenetreImportExcel> f, string nom = "commande.xlsx", int rang = 1)
    {
        f.FindComponents<InputFile>()[rang].UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3], nom));
        Traiter();
    }

    private static ApercuImport Pret(params AnomalieImport[] anomalies) => new(Feuille, 5, anomalies,
    [
        new LigneImportee(1, 2, "À la demande", null, null, "A001", "ETIQ", 3000, "LM", 92, new(2026, 11, 21), "", null, 0, true),
        new LigneImportee(2, 2, "Appel", 1, null, "A001", "ETIQ", 1000, "LM", 92, new(2026, 11, 20), "APP1", null, 0, false),
        new LigneImportee(3, 3, "Appel", 1, null, "A001", "ETIQ", 2000, "LM", 92, new(2026, 11, 21), "APP2", null, 0, false),
    ], 0, 0);

    [Fact]
    public void Fichier_depose_analyse_puis_import_de_toutes_les_lignes()
    {
        import.AnalyserAsync(Cle, Arg.Any<FichierImport>(), Arg.Any<OptionsImport>(), Arg.Any<CancellationToken>()).Returns(Pret());
        import.ImporterAsync(Cle, Arg.Any<FichierImport>(), Arg.Any<OptionsImport>(), Arg.Any<CancellationToken>())
            .Returns(new ResultatImport(3, 0, 4, 6));
        var fermetures = new List<bool>();
        var f = Fenetre(fermetures);
        Assert.True(Bouton(f, "Analyser").HasAttribute("disabled"));   // pas encore de fichier

        Deposer(f);   // le modèle unique est déjà choisi : l'analyse part seule

        Assert.Contains("3 lignes seront créées", Texte(f.Find(".resultat-analyse")));
        Assert.Contains("1 à la demande, 2 appels", Texte(f.Find(".resultat-analyse")));
        Assert.Equal(3, f.FindAll(".grille-import tbody tr").Count);
        Assert.Contains("de +1", Texte(f.FindAll(".grille-import tbody tr")[1]));
        var importer = Bouton(f, "Importer 3 lignes");
        Assert.False(importer.HasAttribute("disabled"));

        Clic(importer);

        import.Received(1).ImporterAsync(Cle, Arg.Is<FichierImport>(x => x.Nom == "commande.xlsx" && x.Contenu.Length == 3),
            Arg.Is<OptionsImport>(o => o.Modele == Modele && o.Adresse == AdresseImport.ParDefaut && !o.Arrondi), Arg.Any<CancellationToken>());
        Assert.Contains(Notifications.Liste, n => n.Message == "3 lignes importées (lignes 4 à 6).");
        Assert.Equal([true], fermetures);
    }

    [Fact]
    public void Anomalies_bloquantes_groupees_et_cellules_reperees_dans_le_fichier()
    {
        import.AnalyserAsync(Cle, Arg.Any<FichierImport>(), Arg.Any<OptionsImport>(), Arg.Any<CancellationToken>()).Returns(
            new ApercuImport(Feuille, 5, [new AnomalieImport(3, 2, "Quantité illisible « beaucoup ».", true),
                new AnomalieImport(2, 1, "L'article « A001 » n'existe pas.", true), new AnomalieImport(3, 1, "L'article « A001 » n'existe pas.", true)], [], 0, 0));
        var f = Fenetre([]);

        Deposer(f);

        Assert.Contains("Import impossible : 3 anomalies bloquantes", Texte(f.Find(".resultat-analyse")));
        var article = f.FindAll(".liste-anomalies li").Single(li => li.TextContent.Contains("n'existe pas"));
        Assert.Contains("lignes 2 (A), 3 (A)", Texte(article));
        Assert.True(Bouton(f, "Importer").HasAttribute("disabled"));
        // L'aperçu s'ouvre sur le fichier : les cellules en cause sont repérées
        var cellule = f.FindAll(".feuille-import tbody tr")[2].QuerySelectorAll("td")[1];
        Assert.Contains("cellule-bloquante", cellule.ClassName);
        Assert.Equal("Quantité illisible « beaucoup ».", cellule.GetAttribute("title"));
    }

    [Fact]
    public void Avertissements_a_accepter_avant_l_import()
    {
        import.AnalyserAsync(Cle, Arg.Any<FichierImport>(), Arg.Any<OptionsImport>(), Arg.Any<CancellationToken>())
            .Returns(Pret(new AnomalieImport(0, 0, "La commande contient déjà 2 ligne(s) : les lignes importées s'ajouteront après.", false)));
        var f = Fenetre([]);
        Deposer(f);
        Assert.True(Bouton(f, "Importer 3 lignes").HasAttribute("disabled"));

        Changer(f.Find(".accepter-avertissements input"), true);

        Assert.False(Bouton(f, "Importer 3 lignes").HasAttribute("disabled"));
        Clic(Bouton(f, "Importer 3 lignes"));
        import.Received(1).ImporterAsync(Cle, Arg.Any<FichierImport>(), Arg.Is<OptionsImport>(o => o.AvertissementsAcceptes.Count == 1), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Une_option_changee_efface_l_apercu_et_un_refus_est_affiche()
    {
        import.AnalyserAsync(Cle, Arg.Any<FichierImport>(), Arg.Any<OptionsImport>(), Arg.Any<CancellationToken>()).Returns(Pret());
        var f = Fenetre([]);
        Deposer(f);
        Assert.NotEmpty(f.FindAll(".resultat-analyse"));

        Changer(f.Find(".champ-case input[type=checkbox]"), true);   // arrondi au conditionnement

        Assert.Empty(f.FindAll(".resultat-analyse"));
        import.AnalyserAsync(Cle, Arg.Any<FichierImport>(), Arg.Any<OptionsImport>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RegleMetierException("Le fichier ne peut pas être lu."));
        Clic(Bouton(f, "Analyser"));
        Assert.Equal("Le fichier ne peut pas être lu.", Dialogues.Courante?.Message);
        import.Received().AnalyserAsync(Cle, Arg.Any<FichierImport>(), Arg.Is<OptionsImport>(o => o.Arrondi), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Modeles_d_un_ini_proposes_quand_la_table_n_existe_pas()
    {
        import.ModelesAsync(Cle, Arg.Any<CancellationToken>()).Returns(new ModelesImport([], TableAbsente: true));
        import.LireIni(Arg.Any<byte[]>()).Returns([Modele with { Id = 0, Nom = "VYNEX2" }]);
        var f = Fenetre([]);
        Assert.Contains("NEGIMPM", f.Find(".avertissement-saisie").TextContent);

        Deposer(f, "ImportCdeVinex.Ini", rang: 0);

        Assert.Contains("VYNEX2 (.ini)", f.Find("select").TextContent);
        Assert.Contains(Notifications.Liste, n => n.Message.Contains("1 modèle repris de ImportCdeVinex.Ini : VYNEX2"));
        Assert.False(Bouton(f, "Modifier").HasAttribute("disabled"));
    }

    // ---------- Paramétrage d'un modèle ----------
    [Fact]
    public void Modele_enregistre_avec_les_colonnes_en_lettres()
    {
        var retours = new List<(ModeleImport? Modele, bool Supprime)>();
        import.EnregistrerModeleAsync(Arg.Any<ModeleImport>(), Arg.Any<CancellationToken>()).Returns(c => c.Arg<ModeleImport>() with { Id = 12 });
        var f = Render<FenetreModeleImport>(p => p.Add(x => x.Commande, Cle).Add(x => x.Client, "411100 376").Add(x => x.Modele, Modele)
            .Add(x => x.OnFermer, r => retours.Add(r)));

        var article = f.FindAll(".grille-colonnes-import label").Single(l => l.TextContent.Contains("Article")).QuerySelector("input")!;
        Assert.Equal("A", article.GetAttribute("value"));
        Changer(article, "ab");
        Changer(f.FindAll("select")[0], "client");   // propre au client de la commande
        Soumettre(f.Find("form"));

        import.Received(1).EnregistrerModeleAsync(Arg.Is<ModeleImport>(m => m.Id == 7 && m.Colonnes.Article == 28 && m.Colonnes.Quantite == 2
            && m.CompteGeneral == 411100 && m.CompteClient == 376), Arg.Any<CancellationToken>());
        Assert.Equal(12, Assert.Single(retours).Modele!.Id);
    }

    [Fact]
    public void Modele_colonne_invalide_refusee_et_utilisation_sans_enregistrer()
    {
        var retours = new List<(ModeleImport? Modele, bool Supprime)>();
        var f = Render<FenetreModeleImport>(p => p.Add(x => x.Commande, Cle).Add(x => x.Modele, Modele).Add(x => x.OnFermer, r => retours.Add(r)));
        // Champ relu après chaque rendu (les gestionnaires d'événements changent)
        IElement Quantite() => f.FindAll(".grille-colonnes-import label").Single(l => l.TextContent.Contains("Quantité")).QuerySelector("input")!;

        Changer(Quantite(), "A1");
        Soumettre(f.Find("form"));
        Assert.Contains("Quantité : « A1 » n'est pas une colonne", f.Find(".liste-anomalies").TextContent);
        import.DidNotReceive().EnregistrerModeleAsync(Arg.Any<ModeleImport>(), Arg.Any<CancellationToken>());

        Changer(Quantite(), "");
        Soumettre(f.Find("form"));
        Assert.Contains("La colonne de la quantité doit être renseignée.", f.Find(".liste-anomalies").TextContent);

        Changer(Quantite(), "F");
        Clic(Bouton(f, "Utiliser sans enregistrer"));
        var (m, supprime) = Assert.Single(retours);
        Assert.Equal((0, 6, false), (m!.Id, m.Colonnes.Quantite, supprime));
    }
}

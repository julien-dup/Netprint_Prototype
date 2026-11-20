using ClosedXML.Excel;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services.Import;
using M = NetPrint.Modules.Ventes.Services.Import.MoteurImportCommande;
using N = NetPrint.Modules.Ventes.Services.Import.ComposantsImport.Nomenclature;

namespace NetPrint.Modules.Ventes.Tests.Commandes;

// Import d'articles avec nomenclature : lignes des composants générées après leur composé, appels des composants sur leurs
// lignes « à la demande » (créées par l'import, ou existantes en mode E)
public class ComposantsImportTests
{
    private static readonly ArticleLigne Fiche = SaisieLignesServiceTests.Article() with
    {
        Designation = "COFFRET", Unite = "LM", Textes = [.. Enumerable.Repeat("", 19)],
    };

    private static readonly Dictionary<(string, string), IReadOnlyList<N>> Nomenclatures = new()
    {
        [("KIT", "")] = [new N("K1", "", 2, false), new N("K2", "", 1, true)],
    };

    private static readonly Dictionary<(string, string), ArticleLigne> Composants = new()
    {
        [("K1", "")] = Fiche with { Designation = "ETUI", Unite = "UN", StockControle = true },
        [("K2", "")] = Fiche with { Designation = "NOTICE", Unite = "UN", StockControle = false },
    };

    private static readonly Dictionary<string, long> Tnums = new() { ["LM"] = 1000, ["UN"] = 1 };

    private static FeuilleImport Feuille(params object?[][] lignes)
    {
        using var classeur = new XLWorkbook();
        var f = classeur.AddWorksheet("Commande");
        for (var i = 0; i < lignes.Length; i++)
            for (var j = 0; j < lignes[i].Length; j++)
                switch (lignes[i][j])
                {
                    case string s: f.Cell(i + 1, j + 1).Value = s; break;
                    case int n: f.Cell(i + 1, j + 1).Value = n; break;
                    case DateTime d: f.Cell(i + 1, j + 1).Value = d; break;
                }
        using var flux = new MemoryStream();
        classeur.SaveAs(flux);
        return FeuilleImport.Lire("commande.xlsx", flux.ToArray());
    }

    private static M.Referentiel Referentiel(params M.LigneALaDemande[] existantes) => new(
        Contexte: SaisieLignesServiceTests.Contexte() with { AdresseParDefaut = 1 },
        Articles: new Dictionary<string, IReadOnlyList<M.ArticleImport>>
        {
            ["KIT"] = [new M.ArticleImport("KIT", "", "", 50m, Fiche with { Nomenclature = true })],
            ["A001"] = [new M.ArticleImport("A001", "", "", 80m, Fiche)],
        },
        Tnums: Tnums, Adresses: new HashSet<int> { 1 }, LignesALaDemande: existantes, LignesExistantes: existantes.Length,
        DerniereLigne: existantes.Length == 0 ? 0 : 9, DevisExiste: true, ClientEdi: false, Aujourdhui: new(2026, 11, 20));

    private static ModeleImport Modele(GenerationLignes generation) => new()
    {
        Nom = "Essai", Generation = generation, LigneTitres = 1, PremiereLigne = 2,
        Colonnes = new ColonnesImport { Article = 1, Quantite = 2, DateLivraison = 3, Prix = 4, NumeroAppel = 5, NumeroAdresse = 6 },
    };

    private static M.Resultat Generer(GenerationLignes generation, M.Referentiel r, params (string Article, int Quantite)[] lignes) =>
        M.Generer(Feuille([["Article", "Qté", "Date", "Prix", "Appel", "Adresse"],
            .. lignes.Select(l => new object?[] { l.Article, l.Quantite, new DateTime(2026, 12, 1), 50, "APP", 1 })]),
            new OptionsImport { Modele = Modele(generation) }, r);

    [Fact]
    public void Ligne_normale_d_un_compose_suivie_de_ses_composants()
    {
        var r = Generer(GenerationLignes.Appels, Referentiel(), ("A001", 100), ("KIT", 1000));
        Assert.DoesNotContain(r.Anomalies, a => a.Bloquante);
        var anomalies = ComposantsImport.Developper(r.Lignes, Referentiel().Contexte, Nomenclatures, Composants, Tnums, new Dictionary<int, ComposantsImport.ExistanteComposee>());

        Assert.Empty(anomalies);
        Assert.Equal(["A001", "KIT", "K1", "K2"], r.Lignes.Select(g => g.Ligne.Article));
        Assert.Equal([1, 2, 3, 4], r.Lignes.Select(g => g.Rang));
        var (k1, k2) = (r.Lignes[2], r.Lignes[3]);
        Assert.Equal((2, 2000, "ETUI", true, false, 0m), (k1.RangCompose, k1.Ligne.Quantite, k1.Ligne.Designation, k1.Ligne.Gratuite, k1.Ligne.PrixADefinir, k1.Ligne.PrixBrut ?? 0));
        Assert.Equal((2, 1000, false, true, 1L), (k2.RangCompose, k2.Ligne.Quantite, k2.Ligne.Gratuite, k2.Ligne.PrixADefinir, k2.Tnum));
        Assert.Null(r.Lignes[1].RangCompose);
        Assert.Equal([("K1", 2000)], ComposantsImport.BesoinsStock(r.Lignes).Select(b => (b.Article, b.Besoin)));   // K2 non géré en stock
    }

    [Fact]
    public void Mode_2_appels_des_composants_sur_leurs_lignes_a_la_demande()
    {
        var r = Generer(GenerationLignes.ALaDemandeEtAppels, Referentiel(), ("KIT", 300), ("KIT", 200));
        ComposantsImport.Developper(r.Lignes, Referentiel().Contexte, Nomenclatures, Composants, Tnums, new Dictionary<int, ComposantsImport.ExistanteComposee>());

        // À la demande KIT 500, K1, K2 ; appel KIT 300, ses composants ; appel KIT 200, ses composants
        Assert.Equal(["KIT", "K1", "K2", "KIT", "K1", "K2", "KIT", "K1", "K2"], r.Lignes.Select(g => g.Ligne.Article));
        Assert.Equal([1000, 500], r.Lignes.Skip(1).Take(2).Select(g => g.Ligne.Quantite ?? 0));
        Assert.All(r.Lignes.Skip(1).Take(2), g => Assert.Equal(StatutsLigne.ALaDemande, g.Ligne.Statut));
        var (appel, a1, a2) = (r.Lignes[3], r.Lignes[4], r.Lignes[5]);
        Assert.Equal((1, (int?)null), (appel.RangOrigine, appel.RangCompose));
        Assert.Equal((2, 4, 600, StatutsLigne.Normal), (a1.RangOrigine, a1.RangCompose, a1.Ligne.Quantite, a1.Ligne.Statut));
        Assert.Equal((3, 4, 300), (a2.RangOrigine, a2.RangCompose, a2.Ligne.Quantite));
        Assert.Equal((2, 7, 400), (r.Lignes[7].RangOrigine, r.Lignes[7].RangCompose, r.Lignes[7].Ligne.Quantite));
        Assert.Equal([("K1", 1000)], ComposantsImport.BesoinsStock(r.Lignes).Select(b => (b.Article, b.Besoin)));   // appels exclus
    }

    [Fact]
    public void Mode_E_appels_des_composants_sur_les_lignes_existantes()
    {
        var origine = new LigneSaisie
        {
            NumeroLigne = 5, Statut = StatutsLigne.ALaDemande, Article = "KIT", CodeVente = "2", Quantite = 5000, QuantiteOrigine = 5000,
            Unite = "LM", PrixBrut = 50, PrixNet = 50, LigneOrigine = 5,
        };
        LigneSaisie Composant(int n, string article, int quantite, bool soldee = false) => new()
        {
            NumeroLigne = n, Statut = StatutsLigne.ALaDemande, Article = article, Quantite = quantite, QuantiteOrigine = quantite, Unite = "UN",
            LigneOrigine = n, LigneComposee = 5, Soldee = soldee, Gratuite = true,
        };
        var existantes = new Dictionary<int, ComposantsImport.ExistanteComposee>
        {
            [5] = new(origine, [Composant(6, "K1", 10000), Composant(7, "K2", 5000, soldee: true)]),
        };
        var r = Generer(GenerationLignes.AppelsSurExistantes, Referentiel(new M.LigneALaDemande(5, origine)), ("KIT", 300));
        Assert.DoesNotContain(r.Anomalies, a => a.Bloquante);
        ComposantsImport.Developper(r.Lignes, Referentiel().Contexte, Nomenclatures, Composants, Tnums, existantes);

        Assert.Equal(2, r.Lignes.Count);   // composant soldé : pas d'appel
        var k = r.Lignes[1];
        Assert.Equal(("K1", 6, (int?)null, 1, 600), (k.Ligne.Article, k.Ligne.LigneOrigine, k.RangOrigine, k.RangCompose, k.Ligne.Quantite ?? 0));
        Assert.True(k.Ligne.EstAppel);
    }

    [Fact]
    public void Composant_inexistant_ou_unite_inconnue_bloquants()
    {
        var r = Generer(GenerationLignes.Appels, Referentiel(), ("KIT", 1000));
        var anomalies = ComposantsImport.Developper(r.Lignes, Referentiel().Contexte, Nomenclatures,
            new Dictionary<(string, string), ArticleLigne> { [("K1", "")] = Composants[("K1", "")] with { Unite = "ZZ" } }, Tnums,
            new Dictionary<int, ComposantsImport.ExistanteComposee>());
        Assert.Contains(anomalies, a => a.Bloquante && a.Message.Contains("K2") && a.Message.Contains("n'existe pas"));
        Assert.Contains(anomalies, a => a.Bloquante && a.Message.Contains("« ZZ »"));
    }
}

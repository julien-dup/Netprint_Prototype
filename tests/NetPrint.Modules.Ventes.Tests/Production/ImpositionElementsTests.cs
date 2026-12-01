using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle.Session;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.Production;

// Imposition d'un élément de dossier par le moteur du devis (lot P3b), en lecture seule :
//   - dossier complexe 26160/A de la société 29 (client 411029/1) : type de produit 6, mode d'imposition « 3 » (l'utilisateur
//     renseigne formats et poses, seule la refente est calculée) ;
//   - dernier dossier continu (type de produit 2, mode « 1 » : calcul complet) de la société 9.
public sealed class ImpositionElementsTests(ITestOutputHelper sortie)
{
    private sealed class Utilisateur(int societe) : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() => Task.FromResult(new UtilisateurConnecte("DLP", societe, "TEST", 0));
    }

    private static ImpositionElementsService Service(int societe = 29) =>
        new(new ReferentielsDevis(new ReferentielDevisDb2(BaseDeTest.Configuration)), new ChargementDevisDb2(BaseDeTest.Configuration),
            new Utilisateur(societe));

    private static (ProduitImpose Produit, List<ZonesElementImpose> Elements) Dossier(string filtre = "a.RSOC = 29 AND a.RDOSS = 26160 AND a.CCDCLE = 'A'")
    {
        using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        cnx.Open();
        using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"""
            SELECT a.CCAT, a.CCODHT, a.CCLRFF, a.CCHAFF, a.CC3CFF, e.F3LRFF, e.F3HAFF, e.F33CFF, e.F3LRFO, e.F3HAFO, e.F3LRFT, e.F3HAFT, e.F3LRFP,
                   e.F3HAFP, e.F3PAP, e.F3POSE, e.F3POSL, e.F3POSH, e.F3TYBA, e.F3LOUH, e.F3CRO, e.F3CVO, e.F3CBAS, e.F3PQDF, e.F3CLDF, e.F3NBFT,
                   e.F3FOUB, e.F3SORT, e.F3SSOR, e.F3BCK, e.F3GRAM, e.F3COUL, e.F3PROV, e.F3FOND, e.F3TFON, e.F3PLI, e.F3PAGE, e.F3DOUG, e.F3TDG,
                   e.F3BOFL, e.F3PRPI, e.F3FIPR, e.F3SECP
            FROM NP11F.AB001 a JOIN NP11F.AB003 e ON e.RSOC = a.RSOC AND e.RDOSS = a.RDOSS AND e.F3DCLE = a.CCDCLE
            WHERE {filtre} ORDER BY e.F3LIG
            """;
        using var rd = cmd.ExecuteReader();
        ProduitImpose? produit = null;
        var elements = new List<ZonesElementImpose>();
        string S(int i) => Convert.ToString(rd.GetValue(i))!.Trim();
        decimal D(int i) => Convert.ToDecimal(rd.GetValue(i));
        int N(int i) => Convert.ToInt32(rd.GetValue(i));
        while (rd.Read())
        {
            produit ??= new ProduitImpose(S(0), S(1), D(2), D(3), D(4));
            elements.Add(new ZonesElementImpose
            {
                LargeurFini = D(5), HauteurFini = D(6), Cote3Fini = D(7), LargeurOuvert = D(8), HauteurOuvert = D(9), LargeurTirage = D(10),
                HauteurTirage = D(11), LargeurPapier = D(12), HauteurPapier = D(13), CodePapier = N(14), Poses = N(15), PosesLargeur = N(16),
                PosesHauteur = N(17), TypeBascule = S(18), Sens = S(19), CouleursRecto = N(20), CouleursVerso = N(21), CouleursBascule = N(22),
                PlaquesDifferentes = N(23), CouleursDifferentes = N(24), NbFeuilles = N(25), FeuilleOuBobine = S(26), Sorte = S(27), SousSorte = S(28),
                Bck = S(29), Grammage = N(30), Coloris = S(31), Provenance = S(32), FondPerdu = S(33) == "" ? "N" : S(33), TailleFondPerdu = D(34),
                TypePli = S(35), Pages = Math.Max(1, N(36)), Depassant = S(37), TailleDepassant = D(38), BordFeuille = N(39), PrisePince = N(40),
                FinPression = N(41), Machine = S(42),
            });
        }
        Assert.NotNull(produit);
        return (produit, elements);
    }

    [FactDb2]
    public async Task Element_inchange_pas_reimpose()
    {
        var (produit, elements) = Dossier();
        var r = await Service().ImposerAsync(produit, elements[0], elements[0]);
        Assert.False(r.Refaite);
        Assert.Null(r.Erreur);
    }

    // Taille du fond perdu par défaut appliquée aussi à l'état précédent : un élément inchangé n'est pas réimposé
    [FactDb2]
    public async Task Fond_perdu_sans_taille_inchange_pas_reimpose()
    {
        var (produit, elements) = Dossier();
        var e = elements[0] with { FondPerdu = "O", TailleFondPerdu = 0, Depassant = "", TailleDepassant = 2 };
        Assert.False((await Service().ImposerAsync(produit, e, e)).Refaite);
    }

    // Mode « 3 » : poses à saisir, des poses effacées sont refusées (805), comme dans DEV100 et DOS520
    [FactDb2]
    public async Task Mode_saisie_complete_poses_effacees_refusees()
    {
        var (produit, elements) = Dossier();
        var e = elements[0];
        var r = await Service().ImposerAsync(produit, e with { Poses = 0, PosesLargeur = 0, PosesHauteur = 0 }, e);
        Assert.True(r.Refaite);
        Assert.Contains("805", r.Erreur);
    }

    // Mode « 1 » (continu) : poses et développement recalculés quand les poses sont effacées
    [FactDb2]
    public async Task Continu_poses_recalculees_quand_elles_sont_effacees()
    {
        var (produit, elements) = Dossier("""
            a.RSOC = 9 AND (a.RDOSS, a.CCDCLE) = (SELECT d.RDOSS, d.CCDCLE FROM NP11F.AB001 d JOIN NP11F.AA0009 c ON c.RSOC = d.RSOC AND c.RCAT = d.CCAT
              WHERE d.RSOC = 9 AND c.TTYPDT = '2' AND d.CCTAGS = ' ' AND EXISTS (SELECT 1 FROM NP11F.AB003 x WHERE x.RSOC = d.RSOC AND x.RDOSS = d.RDOSS
              AND x.F3DCLE = d.CCDCLE AND x.F3POSE > 0 AND x.F3SECP NOT IN (' ', '***'))
              ORDER BY d.CCDATA DESC, d.CCDATM DESC, d.CCDATJ DESC FETCH FIRST 1 ROW ONLY)
            """);
        var calcules = 0;
        foreach (var e in elements.Where(x => x.Poses > 0 && x.Machine is not ("" or "***")))
        {
            var r = await Service(9).ImposerAsync(produit, e with { Poses = 0, PosesLargeur = 0, PosesHauteur = 0 }, e);
            sortie.WriteLine($"{e.Machine} {e.Sorte} : poses {e.Poses}, tirage {e.LargeurTirage}×{e.HauteurTirage} → poses {r.Zones.Poses}, " +
                             $"tirage {r.Zones.LargeurTirage}×{r.Zones.HauteurTirage} {r.Erreur}");
            Assert.True(r.Refaite);
            if (r.Erreur is null) { Assert.True(r.Zones.Poses > 0); calcules++; }
        }
        Assert.True(calcules > 0);
    }

    [FactDb2]
    public async Task Papier_recherche_dans_la_sorte()
    {
        var (produit, elements) = Dossier();
        var e = elements.First(x => x.CodePapier is > 0 and not 999999 && x.Machine is not ("" or "***"));
        var r = await Service().ImposerAsync(produit, e with { CodePapier = 0 }, e);
        sortie.WriteLine($"papier {e.CodePapier} ({e.LargeurPapier}×{e.HauteurPapier}) → {r.Zones.CodePapier} ({r.Zones.LargeurPapier}×{r.Zones.HauteurPapier}) {r.Erreur}");
        Assert.Null(r.Erreur);
        Assert.Equal(e.CodePapier, r.Zones.CodePapier);   // retrouvé par sorte, grammage, coloris et format
        Assert.Equal(e.CodePapier, r.Papier?.Code);
    }

    // Alignement du 01/12 : SPMACH (machine de tirage, formats, verso) avant l'imposition, comme la saisie du devis. Les éléments
    // réels récents des sociétés d'essai, réimposés, ne doivent pas être refusés par SPMACH (ils sont passés par DOS520)
    [FactDb2]
    public async Task Elements_reels_acceptes_par_SPMACH()
    {
        var refus = new List<string>();
        var vus = 0;
        foreach (var societe in new[] { 29, 9, 8, 25 })
        {
            var (produits, lignes) = Dossiers($"""
                a.RSOC = {societe} AND (a.RDOSS, a.CCDCLE) IN (SELECT d.RDOSS, d.CCDCLE FROM NP11F.AB001 d WHERE d.RSOC = {societe}
                  AND d.CCTYPC IN ('1', '2') ORDER BY d.CCDATA DESC, d.CCDATM DESC, d.CCDATJ DESC FETCH FIRST 30 ROWS ONLY)
                AND e.F3SECP NOT IN (' ', '***')
                """);
            foreach (var (cle, e) in lignes)
            {
                vus++;
                var r = await Service(societe).ImposerAsync(produits[cle], e, null);
                if (r.Erreur is { } m && System.Text.RegularExpressions.Regex.IsMatch(m, @"\((420|421|41|44|1678)\)"))
                    refus.Add($"{societe} {cle} {e.Machine} {e.LargeurTirage}×{e.HauteurTirage} papier {e.LargeurPapier}×{e.HauteurPapier} : {m}");
            }
        }
        foreach (var r in refus) sortie.WriteLine(r);
        sortie.WriteLine($"{refus.Count} refus SPMACH sur {vus} éléments");
        Assert.True(vus > 0);
        Assert.Empty(refus);
    }

    // Plusieurs dossiers : produit par dossier, éléments avec la clé de leur dossier
    private static (Dictionary<string, ProduitImpose> Produits, List<(string Cle, ZonesElementImpose Element)> Lignes) Dossiers(string filtre)
    {
        using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        cnx.Open();
        using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"SELECT DISTINCT a.RDOSS, a.CCDCLE FROM NP11F.AB001 a JOIN NP11F.AB003 e ON e.RSOC = a.RSOC AND e.RDOSS = a.RDOSS AND e.F3DCLE = a.CCDCLE WHERE {filtre}";
        var cles = new List<(int, string)>();
        using (var rd = cmd.ExecuteReader())
            while (rd.Read()) cles.Add((Convert.ToInt32(rd.GetValue(0)), Convert.ToString(rd.GetValue(1))!.Trim()));
        var societe = System.Text.RegularExpressions.Regex.Match(filtre, @"a\.RSOC = (\d+)").Groups[1].Value;
        var produits = new Dictionary<string, ProduitImpose>();
        var lignes = new List<(string, ZonesElementImpose)>();
        foreach (var (numero, cle) in cles)
        {
            var (produit, elements) = Dossier($"a.RSOC = {societe} AND a.RDOSS = {numero} AND a.CCDCLE = '{(cle == "" ? " " : cle)}' AND e.F3SECP NOT IN (' ', '***')");
            produits[$"{numero}/{cle}"] = produit;
            lignes.AddRange(elements.Select(e => ($"{numero}/{cle}", e)));
        }
        return (produits, lignes);
    }

    [FactDb2]
    public async Task Pages_nulles_refusees()
    {
        var (produit, elements) = Dossier();
        var r = await Service().ImposerAsync(produit, elements[0] with { Pages = 0 }, elements[0]);
        Assert.Contains("799", r.Erreur);
    }
}

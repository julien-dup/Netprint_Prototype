using NetPrint.Modules.Logistique.Donnees;
using NetPrint.Modules.Logistique.Impressions;
using NetPrint.Modules.Logistique.Services;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Donnees;
using Xunit.Abstractions;

namespace NetPrint.Modules.Logistique.Tests;

// Remarque de David (13/11) : documents joints au BL selon la fiche client (EnvoideBL, EXPEMANA2, EXP045P, EXP046P / P2)
public class DocumentsJointsBlTests(ITestOutputHelper sortie)
{
    private static OptionsJointsBl Options(bool certificat = true, string colisage = "1", bool sousTraitance = false, bool frais = false) =>
        new(certificat, ["Nous certifions que les produits livrés…", "", "sont conformes."], ["Le responsable qualité", ""], colisage,
            sousTraitance, frais);

    private static LigneCertificatBrute Ligne(int element, string article, string lot, decimal quantite, bool sansCode = false) =>
        new(element, 26748, "9", "CDE-123", sansCode, article, "01", "ÉTUI 50 ML", "REF-IMP", "SPEC-7", "APP-1", lot, quantite,
            new DateOnly(2026, 11, 13));

    [Fact]
    public void Certificat_une_page_par_element_article_et_lot_quantite_du_lot_cumulee()
    {
        var m = DocumentsJointsBl.Certificat(808001, Options(),
            [Ligne(1, "A1", "L1", 100), Ligne(1, "A1", "L1", 50), Ligne(1, "A1", "L2", 30), Ligne(2, "B2", "L3", 10, sansCode: true),
             Ligne(1, "A1", "L1", 20) with { NumeroAppel = "APP-2" }])!;

        Assert.Equal([150m, 30m, 10m, 20m], m.Pages.Select(p => p.Quantite));   // un autre appel : une autre page
        Assert.Equal("A1 01", m.Pages[0].Article);
        Assert.Equal("", m.Pages[2].Article);                       // AB001.CCOP10 = 'O' : code article non imprimé
        Assert.Equal(["Nous certifions que les produits livrés…", "sont conformes."], m.Textes);
        Assert.Equal(["Le responsable qualité"], m.Signatures);
    }

    [Theory]
    [InlineData(false, false, false)]    // fiche client sans certificat
    [InlineData(true, true, false)]      // BL de frais (aucun article stocké) : rien, comme EnvoideBL
    [InlineData(true, false, true)]
    public void Certificat_selon_la_fiche_client(bool demande, bool frais, bool attendu) =>
        Assert.Equal(attendu, DocumentsJointsBl.Certificat(1, Options(certificat: demande, frais: frais), [Ligne(1, "A1", "L1", 1)]) is not null);

    private static LigneColisageBrute Carton(string article, int opr, int colisage, decimal quantite) =>
        new(26748, "9", "CDE-123", article, "désignation BL", "REF-" + article, "Désignation " + article, quantite, opr, 2, colisage);

    private static readonly EnteteColisageBrut Entete = new(808001, ["IMPRIMERIE"], ["CLIENT"], 2, 5, 120);

    [Fact]
    public void Colisage_par_article_ou_par_carton()
    {
        IReadOnlyList<LigneColisageBrute> lignes = [Carton("B", 10, 2, 100), Carton("A", 10, 1, 50), Carton("A", 10, 2, 60)];

        var parArticle = DocumentsJointsBl.Colisage(Options(colisage: "1"), Entete, lignes)!;
        Assert.False(parArticle.ParCarton);
        Assert.Equal(["A", "B"], parArticle.Groupes.Select(g => g.Article));
        Assert.Equal(["10-1", "10-2"], parArticle.Groupes[0].Lignes.Select(l => l.Carton));

        var parCarton = DocumentsJointsBl.Colisage(Options(colisage: "2"), Entete, lignes)!;
        Assert.True(parCarton.ParCarton);
        Assert.Equal([1, 2], parCarton.Groupes.Select(g => g.Lignes.Count));   // carton 10-1 : A ; carton 10-2 : A et B
    }

    [Theory]
    [InlineData("", false, false)]
    [InlineData("2", true, false)]       // BL de sous-traitance : pas de liste de colisage (EnvoideBL)
    [InlineData("2", false, true)]
    public void Colisage_selon_la_fiche_client(string colisage, bool sousTraitance, bool attendu) =>
        Assert.Equal(attendu, DocumentsJointsBl.Colisage(Options(colisage: colisage, sousTraitance: sousTraitance), Entete,
            [Carton("A", 1, 1, 1)]) is not null);

    [Fact]
    public void Les_documents_se_generent_en_pdf()
    {
        var certificat = DocumentsJointsBl.Certificat(808001, Options(), [Ligne(1, "A1", "L1", 100), Ligne(1, "A1", "L2", 30)])!;
        var colisage = DocumentsJointsBl.Colisage(Options(colisage: "2"), Entete, [Carton("A", 10, 1, 50)])!;

        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(DocumentsPdf.Generer("c.pdf", new DocumentCertificatConformite(certificat, null, false)).Contenu[..4]));
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(DocumentsPdf.Generer("l.pdf", new DocumentListeColisage(colisage, true)).Contenu[..4]));
    }

    // Lecture réelle (NP11F, lecture seule) : dernier BL de Clarins (certificat), BL 814093 de la société 9 (sous-traitance synchro),
    // BL 165261 de Dior (liste par carton, 87 palettes) et 165227 de LVMH (liste par article, 108 palettes)
    [FactDb2(Skip = "DONNÉES DB2 (03/12) : jeu d'essai de la base de test changé, test à revoir. Échec : Assert.Equal() Failure: Strings differ ")]
    public async Task Documents_joints_de_vrais_bl()
    {
        var donnees = new EditionBlDb2(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"SELECT MAX(HNOBL) FROM {BaseDb2.Bibliotheque(BaseDeTest.Configuration)}.EXP009 WHERE RSOC = 8 AND HGENE = 411100 AND HCLIE = 376";
        var blClarins = Convert.ToInt32(await cmd.ExecuteScalarAsync());

        var o = (await donnees.LireOptionsJointsAsync(8, blClarins, default))!;
        Assert.True(o.Certificat);
        var certificat = DocumentsJointsBl.Certificat(blClarins, o, await donnees.LireCertificatAsync(8, blClarins, default));
        sortie.WriteLine($"Clarins : BL {blClarins}, {certificat?.Pages.Count ?? 0} page(s) de certificat");
        if (certificat is not null) DocumentsPdf.Generer("c.pdf", new DocumentCertificatConformite(certificat, null, false));

        // BL de sous-traitance synchro (EXP009.HSTR = O) : pas de liste de colisage, comme EnvoideBL
        o = (await donnees.LireOptionsJointsAsync(9, 814093, default))!;
        Assert.True(o.SousTraitance);
        Assert.False(DocumentsJointsBl.AvecColisage(o));

        foreach (var (bl, mode, palettes) in new[] { (165261, "2", 87), (165227, "1", 108) })   // Dior par carton, LVMH par article
        {
            o = (await donnees.LireOptionsJointsAsync(8, bl, default))!;
            Assert.Equal(mode, o.Colisage);
            var lu = (await donnees.LireColisageAsync(8, bl, default))!.Value;
            var colisage = DocumentsJointsBl.Colisage(o, lu.Entete, lu.Lignes);
            Assert.NotNull(colisage);
            Assert.Equal(palettes, lu.Lignes.Sum(l => l.UnitesConditionnement));
            sortie.WriteLine($"BL {bl} : {lu.Lignes.Count} ligne(s), {colisage!.Groupes.Count} groupe(s), " +
                             $"{lu.Entete.Palettes} palettes / {lu.Entete.Cartons} cartons / {lu.Entete.PoidsBrut} kg");
            DocumentsPdf.Generer("l.pdf", new DocumentListeColisage(colisage, false));
        }    }
}
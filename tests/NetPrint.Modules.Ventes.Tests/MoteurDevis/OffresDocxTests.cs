using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Offres de prix, lot O1 : règles d'Offre.exe appliquées au .docx avant l'impression (sans base, sans Word)
public class OffresDocxTests
{
    [Fact]
    public void Logo_avec_enseigne_dans_l_ordre_d_Offre()
    {
        Assert.Equal(new[]
        {
            "LogoOfr.jpg", "LogoOfr00082.jpg", "Logo00082.jpg",
            "LogoOfr.bmp", "LogoOfr00082.bmp", "Logo00082.bmp",
        }, OffresDocx.NomsLogo(8, "2"));
    }

    [Fact]
    public void Logo_sans_enseigne() =>
        Assert.Equal(new[] { "LogoOfr.jpg", "LogoOfr0008.jpg", "Logo0008.jpg", "LogoOfr.bmp", "LogoOfr0008.bmp", "Logo0008.bmp" },
            OffresDocx.NomsLogo(8, " "));

    [Theory]
    [InlineData("INTERPARFUMS", "INTERPARFUMS Offre 95875-0.pdf")]
    [InlineData("A/B:C", "A B C Offre 95875-0.pdf")]
    [InlineData("", "Offre 95875-0.pdf")]
    public void Nom_du_pdf(string motDirecteur, string attendu) => Assert.Equal(attendu, OffresDocx.NomPdf(motDirecteur, 95875, 0));

    [Fact]
    public void Impression_sans_logo_retire_les_reperes_de_saut_de_page()
    {
        var docx = Document("Suite à votre demande", OffresDocx.RepereSautDePage, "Prix H.T.");
        var imprime = OffresDocx.PourImpression(docx, null);
        var (textes, entetes, images) = Contenu(imprime);
        Assert.DoesNotContain(textes, t => t.Contains("saut de page"));
        Assert.Contains("Prix H.T.", textes);
        Assert.Equal(0, entetes);
        Assert.Equal(0, images);
        Assert.Contains(OffresDocx.RepereSautDePage, Contenu(docx).Textes);   // l'original n'est pas modifié
    }

    [Fact]
    public void Impression_avec_logo_ajoute_un_fond_de_page_dans_l_en_tete()
    {
        var logo = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10 };   // début d'un JPEG : le contenu n'est pas relu
        var (_, entetes, images) = Contenu(OffresDocx.PourImpression(Document("Offre de prix"), (logo, ".jpg")));
        Assert.Equal(1, entetes);
        Assert.Equal(1, images);
    }

    [Fact]
    public void Impression_applique_les_marges_d_Offre_ini_en_mm()
    {
        // Recette du 20/11 : marges Haut / Bas d'Offre.ini (iMarge) ; gauche et droite non réglées : celles du .docx
        var imprime = OffresDocx.PourImpression(Document("Offre de prix"), null, new MargesOffre(45, 30, null, null));
        using var flux = new MemoryStream(imprime);
        using var doc = WordprocessingDocument.Open(flux, false);
        var marge = doc.MainDocumentPart!.Document.Body!.Descendants<PageMargin>().Single();
        Assert.Equal(2551, marge.Top!.Value);      // 45 mm
        Assert.Equal(1701, marge.Bottom!.Value);   // 30 mm
        Assert.Equal(1417U, marge.Left!.Value);    // valeur par défaut gardée
    }

    [Fact]
    public void Impression_sans_marges_reglees_ne_touche_pas_a_la_mise_en_page()
    {
        var imprime = OffresDocx.PourImpression(Document("Offre de prix"), null, new MargesOffre(null, null, null, null));
        using var flux = new MemoryStream(imprime);
        using var doc = WordprocessingDocument.Open(flux, false);
        Assert.Empty(doc.MainDocumentPart!.Document.Body!.Descendants<PageMargin>());
    }

    private static byte[] Document(params string[] paragraphes)
    {
        using var flux = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(flux, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var principal = doc.AddMainDocumentPart();
            principal.Document = new Document(new Body(paragraphes.Select(p => new Paragraph(new Run(new Text(p)))).ToArray<DocumentFormat.OpenXml.OpenXmlElement>()));
            principal.Document.Save();
        }
        return flux.ToArray();
    }

    private static (List<string> Textes, int Entetes, int Images) Contenu(byte[] docx)
    {
        using var flux = new MemoryStream(docx);
        using var doc = WordprocessingDocument.Open(flux, false);
        var principal = doc.MainDocumentPart!;
        return (principal.Document.Body!.Descendants<Text>().Select(t => t.Text).ToList(),
            principal.HeaderParts.Count(),
            principal.HeaderParts.Sum(h => h.ImageParts.Count()));
    }
}

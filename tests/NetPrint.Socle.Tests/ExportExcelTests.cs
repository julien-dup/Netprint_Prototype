// Dépendance ClosedXML (licence MIT) : fabrication des .xlsx de l'export des grilles — ici pour relire le classeur produit
using System.Diagnostics;
using ClosedXML.Excel;
using NetPrint.Socle.Documents;

namespace NetPrint.Socle.Tests;

public class ExportExcelTests
{
    private static IXLWorksheet Relire(byte[] octets) => new XLWorkbook(new MemoryStream(octets)).Worksheet(1);

    private static TableauAffiche Tableau(string titre, (string Entete, bool Nombre)[] colonnes, params string[][] lignes) =>
        new(titre, [.. colonnes.Select(c => new ColonneAffichee(c.Entete, c.Nombre))], lignes);

    [Fact]
    public void Fabriquer_ecrit_l_entete_en_gras_fige_avec_filtre()
    {
        var f = Relire(ExportExcel.Fabriquer(Tableau("Factures", [("N°", true), ("Client", false)], ["12", "DUPONT"])));
        Assert.Equal("N°", f.Cell("A1").GetString());
        Assert.True(f.Cell("A1").Style.Font.Bold);
        Assert.Equal(1, f.SheetView.SplitRow);
        Assert.True(f.AutoFilter.IsEnabled);
    }

    [Fact]
    public void Fabriquer_ecrit_nombres_dates_et_textes()
    {
        var f = Relire(ExportExcel.Fabriquer(Tableau("Essai", [("Compte", false), ("Date", false), ("HT", true)],
            ["0041100", "23/11/2026", "1 234,56"])));
        Assert.Equal(XLDataType.Text, f.Cell("A2").DataType);
        Assert.Equal("0041100", f.Cell("A2").GetString());
        Assert.Equal(XLDataType.DateTime, f.Cell("B2").DataType);
        Assert.Equal(new DateTime(2026, 11, 23), f.Cell("B2").GetDateTime());
        Assert.Equal("dd/mm/yyyy", f.Cell("B2").Style.NumberFormat.Format);
        Assert.Equal(XLDataType.Number, f.Cell("C2").DataType);
        Assert.Equal(1234.56, f.Cell("C2").GetDouble(), 6);
        Assert.Equal("#,##0.00", f.Cell("C2").Style.NumberFormat.Format);
    }

    [Fact]
    public void Fabriquer_retire_les_colonnes_sans_entete_ni_contenu()
    {
        var f = Relire(ExportExcel.Fabriquer(Tableau("Essai", [("A", false), ("", false), ("C", false)], ["a", "", "c"], ["a2", " ", "c2"])));
        Assert.Equal("A", f.Cell("A1").GetString());
        Assert.Equal("C", f.Cell("B1").GetString());
        Assert.Equal("c2", f.Cell("B3").GetString());
        Assert.True(f.Cell("C1").IsEmpty());
    }

    [Fact]
    public void Fabriquer_laisse_vides_les_cellules_vides()
    {
        var f = Relire(ExportExcel.Fabriquer(Tableau("Essai", [("A", false), ("B", true)], ["a", ""], ["", "12"])));
        Assert.True(f.Cell("B2").IsEmpty());
        Assert.True(f.Cell("A3").IsEmpty());
        Assert.Equal(12, f.Cell("B3").GetDouble());
    }

    [Fact]
    public void Fabriquer_complete_les_lignes_courtes()
    {
        var f = Relire(ExportExcel.Fabriquer(Tableau("Essai", [("A", false), ("B", false), ("C", false)], ["a", "b"])));
        Assert.Equal("b", f.Cell("B2").GetString());
        Assert.True(f.Cell("C2").IsEmpty());
    }

    [Fact]
    public void Fabriquer_nomme_la_feuille_sans_caracteres_interdits()
    {
        var f = Relire(ExportExcel.Fabriquer(Tableau("Devis / Offres [test] : liste complète des devis", [("A", false)], ["a"])));
        Assert.DoesNotContain('/', f.Name);
        Assert.DoesNotContain('[', f.Name);
        Assert.DoesNotContain(':', f.Name);
        Assert.True(f.Name.Length <= 31);
    }

    [Theory]
    [InlineData("Factures", "Factures 2026-11-24.xlsx")]
    [InlineData("", "Export 2026-11-24.xlsx")]
    [InlineData("BL : 2026/11", "BL  202611 2026-11-24.xlsx")]
    public void NomFichier(string titre, string attendu) =>
        Assert.Equal(attendu, ExportExcel.NomFichier(titre, new DateOnly(2026, 11, 24)));

    // Garde-fou contre une régression grossière (style posé cellule par cellule : plus de 10 s), pas une mesure fine :
    // la vérification de GitHub tourne sur une machine partagée, 2 à 3 fois plus lente qu'un poste.
    // Écarté du passage global (04/12) : quand tous les projets de tests tournent en même temps, la mesure dépasse (15,4 s le
    // 04/12) sans régression du code. À lancer seul : dotnet test tests/NetPrint.Socle.Tests --filter Fabriquer_10000 (retirer Skip).
    [Fact(Skip = "DURÉE (04/12) : garde-fou de vitesse faussé par la charge des autres tests (15,4 s pour 15 s). À lancer seul.")]
    public void Fabriquer_10000_lignes_en_moins_de_15_secondes()
    {
        var colonnes = Enumerable.Range(1, 15).Select(i => ($"Colonne {i}", i % 3 == 0)).ToArray();
        var lignes = Enumerable.Range(1, 10_000)
            .Select(l => Enumerable.Range(1, 15).Select(c => c % 3 == 0 ? $"{l},{c:00}" : $"texte {l}-{c}").ToArray()).ToArray();
        var chrono = Stopwatch.StartNew();
        var octets = ExportExcel.Fabriquer(Tableau("Charge", colonnes, lignes));
        Assert.True(chrono.Elapsed < TimeSpan.FromSeconds(15), $"{chrono.Elapsed.TotalSeconds:0.0} s");
        Assert.Equal(10_001, Relire(octets).LastRowUsed()!.RowNumber());
    }
}

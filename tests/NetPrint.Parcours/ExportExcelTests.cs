using System.Globalization;
using ClosedXML.Excel;
using Microsoft.Playwright;

namespace NetPrint.Parcours;

// Charte : toute grille s'exporte vers Excel (clic droit), nombres et dates en vraies valeurs. Joué de bout en bout :
// menu du clic droit (JavaScript), lecture de la grille affichée, classeur fabriqué par le serveur, téléchargement.
[Collection(CollectionNavigateur.Nom)]
public class ExportExcelTests(Navigateur navigateur)
{
    [FactParcours]
    public async Task Export_des_factures_en_vraies_valeurs()
    {
        await using var ecran = await navigateur.OuvrirAsync();
        await ecran.AllerAsync("/facturation/factures");
        var aujourdhui = DateOnly.FromDateTime(DateTime.Today);
        var dates = ecran.Page.Locator("form.panneau-criteres input[type=date]");
        await dates.Nth(0).FillAsync(aujourdhui.AddYears(-2).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await dates.Nth(1).FillAsync(aujourdhui.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await ecran.AgirAsync(() => ecran.Page.ClickAsync("form.panneau-criteres button[type=submit]"));

        // Lignes de données visibles (pas les lignes techniques cachées de la grille, ni « Aucune … ne correspond »)
        var lignes = ecran.Page.Locator("table.grille tbody tr:not(.ligne-vide):has(td):visible");
        if (await lignes.CountAsync() == 0)
            Assert.Fail($"Aucune facture sur deux ans dans la société {Environnement.Societe} : choisir une société qui en a.");

        await lignes.First.ClickAsync(new() { Button = MouseButton.Right });
        var telechargement = await ecran.Page.RunAndWaitForDownloadAsync(
            () => ecran.Page.Locator(".menu-contextuel li", new() { HasTextString = "Exporter vers Excel" }).First.ClickAsync());
        var fichier = Path.Combine(Path.GetTempPath(), $"parcours-{Guid.NewGuid():N}.xlsx");
        try
        {
            await telechargement.SaveAsAsync(fichier);
            Assert.EndsWith(".xlsx", telechargement.SuggestedFilename);
            using var classeur = new XLWorkbook(fichier);
            var feuille = classeur.Worksheet(1);
            Assert.True(feuille.LastRowUsed()!.RowNumber() >= 2, "classeur sans ligne de données");
            Assert.All(feuille.Row(1).CellsUsed(), c => Assert.False(string.IsNullOrWhiteSpace(c.GetString())));
            var donnees = feuille.RangeUsed()!.Rows().Skip(1).SelectMany(r => r.CellsUsed()).ToList();
            Assert.Contains(donnees, c => c.DataType == XLDataType.Number);     // montants
            Assert.Contains(donnees, c => c.DataType == XLDataType.DateTime);   // dates de facture
            Assert.Empty(ecran.Incidents);
        }
        finally
        {
            File.Delete(fichier);
        }
    }
}

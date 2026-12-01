using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace NetPrint.Parcours;

// Éléments d'un dossier de fabrication alignés sur l'onglet Éléments de la saisie du devis (01/12) : liste des dossiers →
// fiche (adresse à jeton) → onglet des éléments ; cadres dans l'ordre du devis, barre de l'élément, listes de choix, charte.
// Lecture seule : rien n'est enregistré.
[Collection(CollectionNavigateur.Nom)]
public partial class ElementsDossierTests(Navigateur navigateur)
{
    // Ordre des cadres de la saisie du devis (PageSaisieDevis), repris par les éléments du dossier
    private static readonly string[] OrdreDuDevis =
        ["Quantités", "Impression", "Formats", "Pli, fonds perdus", "Imposition", "Gâche", "Outils", "Papier", "Calcul"];

    [FactParcours]
    public async Task Elements_d_un_OF_presentes_comme_ceux_du_devis()
    {
        await using var ecran = await navigateur.OuvrirAsync();
        await ecran.AllerAsync("/production/dossiers");
        var criteres = ecran.Page.Locator("form.panneau-criteres");
        await criteres.Locator("select").First.SelectOptionAsync(new SelectOptionValue { Label = "OF" });
        await criteres.Locator("input[type=date]").First.FillAsync(DateTime.Today.AddMonths(-6).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await ecran.AgirAsync(() => criteres.Locator("button[type=submit]").ClickAsync());

        var lignes = ecran.Page.Locator("table.grille tbody tr:not(.ligne-vide):has(td):visible");
        if (await lignes.CountAsync() == 0)
            Assert.Fail($"Aucun OF ouvert depuis six mois dans la société {Environnement.Societe} : choisir une société qui en a.");
        await ecran.AgirAsync(() => lignes.First.DblClickAsync());
        Assert.Contains("/j/", ecran.Page.Url);   // fiche ouverte par son adresse à jeton

        var onglet = ecran.Page.Locator("nav.onglets-chapitres button", new() { HasTextRegex = OngletElements() });
        Assert.True(await onglet.CountAsync() > 0, "pas d'onglet des éléments sur la fiche ; onglets : "
            + string.Join(", ", await ecran.Page.Locator("nav.onglets-chapitres button").AllInnerTextsAsync()) + $" ({ecran.Page.Url})");
        await ecran.AgirAsync(() => onglet.First.ClickAsync());
        var saisie = ecran.Page.Locator(".elements-dossier:visible");
        await saisie.Locator(".selecteur-elements").WaitForAsync();

        if (await saisie.Locator(".grille-saisie").CountAsync() > 0)
        {
            var cadres = (await saisie.Locator(".grille-saisie > fieldset > legend").AllInnerTextsAsync()).Select(l => l.Trim()).ToList();
            var positions = OrdreDuDevis.Select(c => cadres.FindIndex(l => l.StartsWith(c, StringComparison.Ordinal))).ToList();
            Assert.True(positions.All(p => p >= 0), "cadres trouvés : " + string.Join(", ", cadres));
            Assert.Equal(positions.OrderBy(p => p), positions);
        }
        // Barre de l'élément comme le devis (ajout, copie, suppression), si le profil peut modifier les dossiers
        var boutons = await saisie.Locator(".barre-element button").AllInnerTextsAsync();
        if (boutons.Count > 0) Assert.Contains(boutons, b => b.Contains("Ajouter un élément"));

        var defauts = (await ecran.DefautsAsync()).Where(d => !d.Contains("chargée(s) à l'ouverture")).ToList();   // une fiche se lit à l'ouverture
        // Quitter la fiche lève son verrou PRTLCK (sinon le dossier resterait verrouillé pour le 5250 et les autres postes)
        await ecran.AllerAsync("/production/dossiers");
        Assert.Empty(defauts);
    }

    // Libellé du chapitre dans DOS005 : « Éléments », « Descriptif élément »… (pas « Complément », « Supplément »)
    [GeneratedRegex(@"(^|\s)[ée]l[ée]ment", RegexOptions.IgnoreCase)]
    private static partial Regex OngletElements();
}

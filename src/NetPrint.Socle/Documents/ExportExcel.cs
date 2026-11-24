// Dépendance ClosedXML (licence MIT) : fabrication des .xlsx de l'export des grilles
using ClosedXML.Excel;

namespace NetPrint.Socle.Documents;

// Une grille telle qu'elle est affichée : en-têtes (Nombre = colonne alignée à droite, classe « nombre ») et textes des
// lignes, dans l'ordre de l'écran (tri et filtres en cours). Lu dans la page par export.js (Web.Commun).
public sealed record ColonneAffichee(string Entete, bool Nombre);

public sealed record TableauAffiche(string Titre, IReadOnlyList<ColonneAffichee> Colonnes, IReadOnlyList<IReadOnlyList<string>> Lignes);

// =====================================================================
// Export Excel des grilles (clic droit → « Exporter vers Excel », décision du 24/11/2026) : une feuille, en-tête en gras
// figé avec filtre automatique, nombres et dates en vraies valeurs (ConversionCellules), largeurs ajustées.
// Les colonnes sans en-tête ni contenu (boutons, icônes d'action) sont retirées.
// =====================================================================
public static class ExportExcel
{
    public const string TypeMime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private const double LargeurMaximale = 60;
    // Ajustement des largeurs sur les premières lignes seulement : le mesurer sur 10 000 lignes coûte plusieurs secondes
    private const int LignesMesurees = 100;

    public static byte[] Fabriquer(TableauAffiche tableau)
    {
        var gardees = Enumerable.Range(0, tableau.Colonnes.Count)
            .Where(c => !string.IsNullOrWhiteSpace(tableau.Colonnes[c].Entete)
                        || tableau.Lignes.Any(l => !string.IsNullOrWhiteSpace(Texte(l, c))))
            .ToArray();

        using var classeur = new XLWorkbook();
        var feuille = classeur.Worksheets.Add(NomFeuille(tableau.Titre));

        for (var c = 0; c < gardees.Length; c++)
            feuille.Cell(1, c + 1).Value = tableau.Colonnes[gardees[c]].Entete;

        // Valeurs écrites cellule par cellule (InsertData, essayé le 24/11, était 3 à 5 fois plus lent) ; formats posés ensuite
        // par plages de cellules consécutives au même format (un style par cellule : plus de 10 s sur 10 000 lignes)
        var formats = new string?[gardees.Length][];
        for (var c = 0; c < gardees.Length; c++) formats[c] = new string?[tableau.Lignes.Count];
        for (var l = 0; l < tableau.Lignes.Count; l++)
        {
            for (var c = 0; c < gardees.Length; c++)
            {
                var texte = Texte(tableau.Lignes[l], gardees[c]);
                if (texte.Length == 0) continue;
                var v = ConversionCellules.Lire(texte, tableau.Colonnes[gardees[c]].Nombre);
                var cellule = feuille.Cell(l + 2, c + 1);
                switch (v.Valeur)
                {
                    case decimal nombre: cellule.Value = (double)nombre; break;
                    case DateTime date: cellule.Value = date; break;
                    default: cellule.Value = (string)v.Valeur; break;
                }
                formats[c][l] = v.Format;
            }
        }

        for (var c = 0; c < gardees.Length; c++)
        {
            var colonne = formats[c];
            for (var debut = 0; debut < colonne.Length;)
            {
                var fin = debut;
                while (fin + 1 < colonne.Length && colonne[fin + 1] == colonne[debut]) fin++;
                if (colonne[debut] is { } format)
                    feuille.Range(debut + 2, c + 1, fin + 2, c + 1).Style.NumberFormat.Format = format;
                debut = fin + 1;
            }
        }

        if (gardees.Length > 0)
        {
            var entete = feuille.Range(1, 1, 1, gardees.Length);
            entete.Style.Font.Bold = true;
            feuille.Range(1, 1, tableau.Lignes.Count + 1, gardees.Length).SetAutoFilter();
            feuille.SheetView.FreezeRows(1);
            foreach (var colonne in feuille.Columns(1, gardees.Length))
            {
                colonne.AdjustToContents(1, Math.Min(tableau.Lignes.Count + 1, LignesMesurees));
                if (colonne.Width > LargeurMaximale) colonne.Width = LargeurMaximale;
            }
        }

        using var flux = new MemoryStream();
        classeur.SaveAs(flux);
        return flux.ToArray();
    }

    // Titre de l'onglet + date du jour : « Factures 2026-11-24.xlsx »
    public static string NomFichier(string titre, DateOnly jour)
    {
        var nom = new string(titre.Where(c => !"<>:\"/\\|?*".Contains(c) && !char.IsControl(c)).ToArray()).Trim();
        return $"{(nom.Length == 0 ? "Export" : nom)} {jour:yyyy-MM-dd}.xlsx";
    }

    // Nom de feuille Excel : 31 caractères au plus, sans : \ / ? * [ ] ni apostrophe en bordure
    private static string NomFeuille(string titre)
    {
        var nom = new string(titre.Where(c => !":\\/?*[]".Contains(c)).ToArray()).Trim().Trim('\'');
        if (nom.Length > 31) nom = nom[..31].Trim();
        return nom.Length == 0 ? "Export" : nom;
    }

    private static string Texte(IReadOnlyList<string> ligne, int colonne) => colonne < ligne.Count ? ligne[colonne] ?? "" : "";
}

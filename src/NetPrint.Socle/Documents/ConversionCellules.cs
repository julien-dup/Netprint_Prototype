using System.Globalization;
using System.Text.RegularExpressions;

namespace NetPrint.Socle.Documents;

// Valeur d'une cellule Excel : texte, nombre (decimal) ou date (DateTime) ; Format = code de format Excel, écrit avec les
// séparateurs invariants (« #,##0.00 » s'affiche « 1 234,56 » dans un Excel français), null pour du texte.
public sealed record ValeurCellule(object Valeur, string? Format)
{
    public static ValeurCellule Texte(string texte) => new(texte, null);
}

// =====================================================================
// Export Excel des grilles (décision du 24/11/2026) : l'export reprend le texte affiché à l'écran, mais un montant ou une
// date devient une vraie valeur Excel (sommable, triable, filtrable par mois) avec un format qui l'affiche à l'identique.
//   - date « jj/mm/aaaa » ou « jj/mm/aaaa hh:mm », dans n'importe quelle colonne, si elle existe (31/02 reste du texte) ;
//   - nombre français (espaces de milliers, virgule, « - » en tête, « % » ou « € » en fin) seulement dans une colonne
//     alignée à droite (classe « nombre » de la grille) ; un entier à zéro de tête (compte 0041100, code postal 07200)
//     reste du texte, sinon Excel supprimerait le zéro.
// =====================================================================
public static partial class ConversionCellules
{
    [GeneratedRegex(@"^\d{2}/\d{2}/\d{4}( \d{2}:\d{2})?$")]
    private static partial Regex ExpressionDate();

    // signe, partie entière (groupée par 3 avec espace, insécable ou fine insécable, ou d'un seul bloc), décimales, suffixe
    [GeneratedRegex(@"^(-?)(\d{1,3}(?:[   ]\d{3})+|\d+)(?:,(\d+))?(?:[   ]?(%|€))?$")]
    private static partial Regex ExpressionNombre();

    public static ValeurCellule Lire(string texte, bool colonneNombre)
    {
        var t = texte.Trim();
        if (t.Length == 0) return ValeurCellule.Texte(texte);

        var d = ExpressionDate().Match(t);
        if (d.Success)
        {
            var avecHeure = d.Groups[1].Success;
            return DateTime.TryParseExact(t, avecHeure ? "dd/MM/yyyy HH:mm" : "dd/MM/yyyy", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date)
                ? new ValeurCellule(date, avecHeure ? "dd/mm/yyyy hh:mm" : "dd/mm/yyyy")
                : ValeurCellule.Texte(texte);
        }

        if (!colonneNombre) return ValeurCellule.Texte(texte);
        var n = ExpressionNombre().Match(t);
        if (!n.Success) return ValeurCellule.Texte(texte);

        var entier = n.Groups[2].Value;
        var decimales = n.Groups[3].Value;
        var groupe = entier.Any(c => !char.IsAsciiDigit(c));
        var chiffres = new string(entier.Where(char.IsAsciiDigit).ToArray());
        if (!groupe && chiffres.Length > 1 && chiffres[0] == '0') return ValeurCellule.Texte(texte);

        var valeur = decimal.Parse(decimales.Length > 0 ? $"{chiffres}.{decimales}" : chiffres, CultureInfo.InvariantCulture);
        if (n.Groups[1].Value == "-") valeur = -valeur;
        var format = (groupe ? "#,##0" : "0") + (decimales.Length > 0 ? "." + new string('0', decimales.Length) : "");
        switch (n.Groups[4].Value)
        {
            case "%": valeur /= 100; format += "%"; break;
            case "€": format += " \"€\""; break;
        }
        return new ValeurCellule(valeur, format);
    }
}

namespace NetPrint.Modules.Atelier.Services;

// =====================================================================
// Consultations communes aux versions (lot T2 de PPG, remontées au socle au lot SA1) : règles sans base.
// Testées par NetPrint.Modules.Atelier.Tests.
// =====================================================================
public static class ReglesConsultationCommunes
{
    // Statuts PROD_ENTITE d'une unité en stock : ni déclarée (0), ni expédiée (5), ni sortie (6), ni retournée (7)
    public static readonly IReadOnlyList<string> StatutsHorsStock = ["0", "5", "6", "7"];

    // Longueurs des zones (AP00F.PEREF, PROD_ENTITE.EMPLACEMENT)
    public const int LongueurArticle = 15;
    public const int LongueurEmplacement = 9;

    // Motif LIKE « commence par » : % et _ saisis sont pris tels quels (échappés par « \ »)
    public static string DebutEmplacement(string saisie) =>
        saisie.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";

    // OF saisi (« 12345A » ou « 1234A ») : n° et clé, comme le PHP (complété à 6 par des zéros à gauche) ; null si invalide
    public static (int Numero, string Cle)? Of(string saisie)
    {
        var s = (saisie ?? "").Trim().Replace("/", "");
        if (s.Length is < 2 or > 6) return null;
        s = s.PadLeft(6, '0');
        return int.TryParse(s[..5], out var numero) && numero > 0 ? (numero, s[5..]) : null;
    }

    // Code d'emplacement mis en forme avec des points (lot T3 de PPG, socle au lot SA3) : STO005.PSEMP1 / 2 / 3 = longueurs
    // des segments ; comme le PHP, code complété à 8, 2e segment si le code le dépasse, 3e segment (le reste) au-delà
    public static string FormaterEmplacement(string code, int longueur1, int longueur2, int longueur3)
    {
        var e = code.PadRight(8);
        var texte = Morceau(e, 0, longueur1);
        if (longueur2 > 0 && e.Length > longueur1 + longueur2) texte += "." + Morceau(e, longueur1, longueur2);
        if (longueur3 > 0 && e.Length > longueur1 + longueur2 + 1) texte += "." + Morceau(e, longueur1 + longueur2, e.Length);
        return texte.TrimEnd('.', ' ');
    }

    private static string Morceau(string texte, int debut, int longueur) =>
        debut >= texte.Length || longueur <= 0 ? "" : texte.Substring(debut, Math.Min(longueur, texte.Length - debut)).Trim();
}

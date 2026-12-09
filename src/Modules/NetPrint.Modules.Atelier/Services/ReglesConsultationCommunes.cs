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
}

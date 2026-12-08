using NetPrint.Modules.Atelier.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Services;

// =====================================================================
// Consultations de la tablette (lot T2) : règles sans base. Testées par NetPrint.Modules.Atelier.ProduitsFinis.Tests.
// =====================================================================
internal static class ReglesConsultation
{
    // Statuts PROD_ENTITE d'une unité en stock : ni déclarée (0), ni expédiée (5), ni sortie (6), ni retournée (7)
    public static readonly IReadOnlyList<string> StatutsHorsStock = ReglesConsultationCommunes.StatutsHorsStock;

    // Plafond de la consultation d'un emplacement : une saisie trop courte (« A ») ramènerait tout le stock
    public const int MaximumUnitesEmplacement = 500;

    // Longueurs des zones (AP00F.PEREF, PROD_ENTITE.EMPLACEMENT, paramètre SSCC de DOS158NAV)
    public const int LongueurArticle = ReglesConsultationCommunes.LongueurArticle;
    public const int LongueurEmplacement = ReglesConsultationCommunes.LongueurEmplacement;
    public const int LongueurSscc = 18;
    public const int LongueurProfil = 10;

    // Motif LIKE « commence par » : % et _ saisis sont pris tels quels (échappés par « \ »)
    public static string DebutEmplacement(string saisie) => ReglesConsultationCommunes.DebutEmplacement(saisie);

    // Paramètre de DOS158NAV (GRAediteEtiquetteSSCC) : société sur 4, SSCC sur 18, profil d'impression sur 10
    public static string ParametreReedition(int societe, string sscc, string profil) =>
        $"{societe:0000}{sscc,-18}{Tronquer(profil.Trim().ToUpperInvariant(), LongueurProfil),-10}";

    private static string Tronquer(string texte, int longueur) => texte.Length <= longueur ? texte : texte[..longueur];
}

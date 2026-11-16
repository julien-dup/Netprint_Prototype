namespace NetPrint.Modules.Production.Contrats;

// =====================================================================
// Dossiers de fabrication vus depuis les autres modules (liens croisés commande ↔ OF, décision du 13/11) : la fiche d'une
// commande montre les OF qui la servent (AB0020 LADOSC / LACLDC) et y mène. La société vient de la session.
// =====================================================================
public interface IDossiersFabrication
{
    // OF qui servent cette commande, ouverts (AB001) ou encore à ouvrir (AB001T), un par n° d'OF
    Task<IReadOnlyList<OfServant>> OfsDeLaCommandeAsync(CommandeOrigine commande, CancellationToken ct = default);

    // En-tête d'une commande simple (type 1) pour sa facturation automatique (F13 de DOS500, AB001FA, saisie comme pour une
    // commande par le module Ventes) ; null si ce n'est pas une commande simple ou si elle n'est pas accessible
    Task<EnteteFacturationDossier?> EnteteFacturationAsync(CommandeOrigine dossier, CancellationToken ct = default);
}

// Bloque : dossier sous-traité à un autre site (CCOP11 = 'O'), comme une commande bloquée
public sealed record EnteteFacturationDossier(int CompteGeneral, int CompteClient, bool Solde, bool Bloque);

// Url : fiche du dossier de fabrication (relative, sans « / » de tête), ou écran d'ouverture si l'OF n'est pas encore ouvert
public sealed record OfServant(NumeroOf Of, int NombreArticles, long QuantiteLancee, decimal QuantiteFabriquee, bool Solde, bool Ouvert,
    string Url);

public static class UrlsProduction
{
    // PDF d'un outil, d'une forme de découpe et de son étude (lot P3d), servis par l'application
    public static string PdfOutil(int numero) => $"api/production/outils/{numero}/pdf";
    public static string PdfForme(int numero) => $"api/production/formes/{numero}/pdf";
    public static string PdfEtudeForme(int numero) => $"api/production/formes/{numero}/etude";

    // Clé à blanc (CCDCLE = ' ') : « _ » dans l'adresse, car une adresse sans clé est l'accès direct par n° (choix si le n° a
    // plusieurs dossiers)
    public const string CleBlanche = "_";

    // Clé lue dans une adresse ou une saisie : majuscules, « _ » = clé à blanc
    public static string CleLue(string? cle)
    {
        var c = (cle ?? "").Trim().ToUpperInvariant();
        return c == CleBlanche ? "" : c;
    }

    // Article ou indice lu dans une adresse : « _ » = blanc, tel qu'en base (pas de majuscules forcées)
    public static string CodeLu(string? v) => v is null || v.Trim() == CleBlanche ? "" : v.Trim();

    public static string Dossier(int numero, string cle) =>
        $"production/dossiers/{numero}/{(string.IsNullOrWhiteSpace(cle) ? CleBlanche : Uri.EscapeDataString(cle.Trim()))}";

    // Modification de l'en-tête du dossier
    public static string EnteteDossier(int numero, string cle) => Dossier(numero, cle) + "/entete";

    // Éléments du dossier (DOS520)
    public static string ElementsDossier(int numero, string cle) => Dossier(numero, cle) + "/elements";

    // Texte libre du dossier (DOS596, lot P4a)
    public static string TexteLibreDossier(int numero, string cle) => Dossier(numero, cle) + "/texte-libre";

    // ARC d'une fabrication simple (ARC100, lot P8a) et son PDF
    public static string ArcDossier(int numero, string cle) => Dossier(numero, cle) + "/arc";
    public static string EditionArcDossier(int numero, string cle, bool apercu = false) =>
        "api/" + Dossier(numero, cle) + "/arc/pdf" + (apercu ? "?apercu=true" : "");

    // Données de fabrication du dossier (DOS570, lot P4b)
    public static string DonneesFabricationDossier(int numero, string cle) => Dossier(numero, cle) + "/donnees-fabrication";

    // Matières du dossier (DOS530, lot P4c)
    public static string MatieresDossier(int numero, string cle) => Dossier(numero, cle) + "/matieres";

    // Texte technique du dossier (DOS560, lot P4d)
    public static string TexteTechniqueDossier(int numero, string cle) => Dossier(numero, cle) + "/texte-technique";

    // Réservations de stock du dossier (ReservationsStocks, lot P6d)
    public static string ReservationsDossier(int numero, string cle) => Dossier(numero, cle) + "/reservations";

    // Articles à fabriquer d'un OF (DOS591, lot P6b)
    public static string ArticlesAFabriquer(int numero, string cle) => Dossier(numero, cle) + "/articles";
    public static string RepartitionDossier(int numero, string cle) => Dossier(numero, cle) + "/repartition";
    // BAG d'un article du dossier (DOS595, lot P7b) ; article à blanc : BAG du dossier (commande simple)
    public static string BagArticle(int numero, string cle, string article, string indice) =>
        $"{Dossier(numero, cle)}/bag/{Code(article)}/{Code(indice)}";
    private static string Code(string? v) => string.IsNullOrWhiteSpace(v) ? CleBlanche : Uri.EscapeDataString(v.Trim());

    // Sous-traitances du dossier (DOS540, lot P7d)
    public static string SousTraitancesDossier(int numero, string cle) => Dossier(numero, cle) + "/sous-traitances";
    // Maquettes du dossier (DOSMAQ, lot P7c)
    public static string MaquettesDossier(int numero, string cle) => Dossier(numero, cle) + "/maquettes";
    // Fiche de composition d'un article du dossier (AFC010, lot P7e)
    public static string FicheComposition(int numero, string cle, string article, string indice) =>
        $"{Dossier(numero, cle)}/fiche-composition/{Code(article)}/{Code(indice)}";

    // Outillage du dossier (DOSAFC, lot P7a)
    public static string OutillageDossier(int numero, string cle) => Dossier(numero, cle) + "/outillage";
    // Éditions PDF (lot P6e) : articles à fabriquer (DOS514), répartition (DOSREPP)
    public static string EditionArticlesAFabriquer(int numero, string cle) => "api/" + Dossier(numero, cle) + "/articles-a-fabriquer/pdf";
    public static string EditionRepartition(int numero, string cle) => "api/" + Dossier(numero, cle) + "/repartition/pdf";

    // Demande d'OF à ouvrir (lot P2b)
    public static string OfAOuvrir(int numero) => $"production/ofs-a-ouvrir?numero={numero}";
}

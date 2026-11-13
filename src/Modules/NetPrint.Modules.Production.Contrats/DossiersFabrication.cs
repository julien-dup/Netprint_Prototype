namespace NetPrint.Modules.Production.Contrats;

// =====================================================================
// Dossiers de fabrication vus depuis les autres modules (liens croisés commande ↔ OF, décision du 13/11) : la fiche d'une
// commande montre les OF qui la servent (AB0020 LADOSC / LACLDC) et y mène. La société vient de la session.
// =====================================================================
public interface IDossiersFabrication
{
    // OF qui servent cette commande, ouverts (AB001) ou encore à ouvrir (AB001T), un par n° d'OF
    Task<IReadOnlyList<OfServant>> OfsDeLaCommandeAsync(CommandeOrigine commande, CancellationToken ct = default);
}

// Url : fiche du dossier de fabrication (relative, sans « / » de tête), vide si l'OF n'est pas encore ouvert
public sealed record OfServant(NumeroOf Of, int NombreArticles, long QuantiteLancee, decimal QuantiteFabriquee, bool Solde, bool Ouvert,
    string Url);

public static class UrlsProduction
{
    // Clé à blanc (CCDCLE = ' ') : « _ » dans l'adresse, car une adresse sans clé est l'accès direct par n° (choix si le n° a
    // plusieurs dossiers)
    public const string CleBlanche = "_";

    public static string Dossier(int numero, string cle) =>
        $"production/dossiers/{numero}/{(string.IsNullOrWhiteSpace(cle) ? CleBlanche : Uri.EscapeDataString(cle.Trim()))}";
}

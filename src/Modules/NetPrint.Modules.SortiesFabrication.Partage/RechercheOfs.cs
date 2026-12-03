namespace NetPrint.Modules.SortiesFabrication.Partage;

// =====================================================================
// Recherche d'un OF pour la saisie des sorties (composant RechercheDossiers du WinDev) : OF de fabrication client (type 1) ou
// de mise en stock (type 2), non sous-traités, du plus récent au plus ancien. Critères facultatifs, combinés.
// =====================================================================
public sealed class RechercheOfs
{
    public int? Numero { get; set; }            // n° d'OF exact
    public int? CompteGeneral { get; set; }     // compte général du client (AB001.RGEN), préposé avec celui de la session
    public int? CompteClient { get; set; }      // compte client (AB001.RCLI)
    public string Client { get; set; } = "";    // contenu dans la raison sociale du client (AA0003.CMODIR)
    public string Article { get; set; } = "";   // début du code d'un article à fabriquer de l'OF (AB0020.LAART)
    public int Type { get; set; }               // 0 : les deux ; 1 fabrication client ; 2 mise en stock
    public bool AvecSoldes { get; set; }        // OF soldés (AB001.CCTAGS = D) compris
}

public static class LimitesRechercheOfs
{
    public const int Lignes = 200;
}

public sealed record OfTrouve(
    int Numero,
    string Cle,
    int Type,                       // AB001.CCTYPC
    string Designation,             // AB001.CCDES1
    string Client,                  // AA0003.CMODIR
    int QuantiteCommandee,          // AB001.CCQTEC
    int QuantiteFabriquee,          // AB001.CCQTEF
    bool Solde);                    // AB001.CCTAGS = D

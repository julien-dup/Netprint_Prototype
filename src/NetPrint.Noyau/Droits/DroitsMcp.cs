using NetPrint.Socle.Droits;

namespace NetPrint.Noyau.Droits;

// =====================================================================
// Droits du serveur MCP (PHP, dépôt mcp-netprint), déclarés par le Noyau : une famille d'outils = un droit de lecture et,
// pour les familles dont des outils écrivent, un droit d'écriture (conception 2026-12-08, § 5.11). Ils se donnent par les
// services comme les autres droits.
//   - Ils n'existent que dans le nouveau modèle (forme SeulementNouveau) : il n'y aura jamais de lignes « MCP* » dans
//     l'ancien système (décision de David du 08/12/2026). En position « Ancien », ils sont refusés à tous, dans le web
//     comme pour le serveur MCP : la table publiée est alors tenue vide.
//   - Découpage lecture / écriture par famille, et droits par société : un utilisateur n'a un droit MCP que sur les
//     sociétés où il lui est donné (décisions de David du 09/12/2026).
//   - Le serveur MCP ne calcule rien : il lit la table des droits résultants (DRTRES), tenue à jour par le web à chaque
//     changement d'administration (ModeleNouveauDb2). Publies = les codes écrits dans cette table (tous les droits MCP).
//   - La table outil -> droit vit dans le serveur PHP ; un outil absent de cette table y est refusé.
// Familles et outils : conception 2026-12-04, § 5.2 (écriture : dupliquer_devis, revaloriser_devis ; dépôt et chiffrage
// d'une commande).
// =====================================================================
public static class DroitsMcp
{
    public const string Groupe = "MCP";

    public const string ChiffreAffaires = "mcp.chiffre-affaires.lire";
    public const string DevisLire = "mcp.devis.lire";
    public const string DevisEcrire = "mcp.devis.ecrire";
    public const string CommandesLire = "mcp.commandes.lire";
    public const string CommandesEcrire = "mcp.commandes.ecrire";
    public const string Entites = "mcp.entites.lire";
    public const string Production = "mcp.production.lire";
    public const string Achats = "mcp.achats.lire";
    public const string Clients = "mcp.clients.lire";

    public static readonly IReadOnlyList<Droit> Tous =
    [
        D(ChiffreAffaires, "MCP : chiffre d'affaires, lecture"),
        D(DevisLire, "MCP : devis, lecture"),
        D(DevisEcrire, "MCP : devis, écriture (dupliquer, revaloriser)"),
        D(CommandesLire, "MCP : commandes, lecture"),
        D(CommandesEcrire, "MCP : commandes, écriture (déposer, chiffrer)"),
        D(Entites, "MCP : entités (façade), lecture"),
        D(Production, "MCP : production, lecture"),
        D(Achats, "MCP : achats, lecture"),
        D(Clients, "MCP : clients, lecture"),
    ];

    // Codes écrits dans la table des droits résultants, lue par le serveur MCP
    public static readonly IReadOnlySet<string> Publies = Tous.Select(d => d.Code).ToHashSet(StringComparer.Ordinal);

    private static Droit D(string code, string libelle) => new(code, libelle, Groupe, new TraductionAncienne.SeulementNouveau());
}

namespace NetPrint.Noyau.Utilisateurs;

// =====================================================================
// « Programmes » PRT000P1 de la connexion Entra ID, à refus par défaut (aucune ligne = refusé ; spec 2026-12-04, § 5.2) :
//   - PRTENTRA : accès à l'écran d'administration des connexions Microsoft ;
//   - familles d'outils du serveur MCP (PHP) : la liste doit rester identique au fichier PHP de la table outil → famille.
// =====================================================================
public static class FamillesMcp
{
    public const string ProgrammeAdministration = "PRTENTRA";

    public static readonly IReadOnlyList<(string Programme, string Libelle)> Toutes =
    [
        ("MCPCA", "Chiffre d'affaires"),
        ("MCPDEVIS", "Devis"),
        ("MCPCDE", "Commandes"),
        ("MCPFACADE", "Entités (façade)"),
        ("MCPPROD", "Production"),
        ("MCPACHAT", "Achats"),
        ("MCPCLIENT", "Clients"),
    ];
}

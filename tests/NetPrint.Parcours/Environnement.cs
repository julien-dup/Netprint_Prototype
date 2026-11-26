namespace NetPrint.Parcours;

// Application visée et session des parcours, par variables d'environnement (jamais de mot de passe dans le dépôt).
// Sans NETPRINT_PARCOURS_URL, les parcours sont ignorés : la CI GitHub n'a ni application lancée ni IBM i.
public static class Environnement
{
    public static string? Url => Lire("NETPRINT_PARCOURS_URL") is { } u ? u.TrimEnd('/') + "/" : null;
    public static string Profil => Lire("NETPRINT_PARCOURS_PROFIL") ?? "";
    public static string Societe => Lire("NETPRINT_PARCOURS_SOCIETE") ?? "";
    public static string CompteGeneral => Lire("NETPRINT_PARCOURS_COMPTE") ?? "";
    public static string MotDePasse => Lire("NETPRINT_PARCOURS_MDP") ?? "";
    public static bool Visible => Lire("NETPRINT_PARCOURS_VISIBLE") == "1";

    // Raison d'ignorer les parcours, ou null s'ils peuvent être joués
    public static string? Absent =>
        Url is null ? "Parcours Playwright : lancer avec NETPRINT_PARCOURS_URL (voir tests/NetPrint.Parcours/LISEZMOI.md)."
        : Profil == "" || Societe == "" || MotDePasse == ""
            ? "Parcours Playwright : NETPRINT_PARCOURS_PROFIL, NETPRINT_PARCOURS_SOCIETE et NETPRINT_PARCOURS_MDP sont obligatoires (mode démo : n'importe quel mot de passe)."
        : null;

    private static string? Lire(string nom) => Environment.GetEnvironmentVariable(nom) is { Length: > 0 } v ? v : null;
}

// Test de parcours : ignoré si l'application à jouer n'est pas donnée
public sealed class FactParcoursAttribute : FactAttribute
{
    public FactParcoursAttribute()
    {
        if (Environnement.Absent is { } raison) Skip = raison;
    }
}

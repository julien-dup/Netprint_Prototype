namespace NetPrint.Parcours;

// Application visée et session des parcours, par variables d'environnement (jamais de mot de passe dans le dépôt).
// Sans NETPRINT_PARCOURS_URL, les parcours sont ignorés : la CI GitHub n'a ni application lancée ni IBM i.
public static class Environnement
{
    public static string? Url => Lire("NETPRINT_PARCOURS_URL") is { } u ? u.TrimEnd('/') + "/" : null;
    public static string Profil => Lire("NETPRINT_PARCOURS_PROFIL") ?? "";
    public static string Societe => Lire("NETPRINT_PARCOURS_SOCIETE") ?? "";
    // Société interdite au profil des parcours (sa ligne « STEssss » à « ** »), propre à la base jouée : facultative
    public static string SocieteRefusee => Lire("NETPRINT_PARCOURS_SOCIETE_REFUSEE") ?? "";
    public static string CompteGeneral => Lire("NETPRINT_PARCOURS_COMPTE") ?? "";
    public static string MotDePasse => Lire("NETPRINT_PARCOURS_MDP") ?? "";
    public static bool Visible => Lire("NETPRINT_PARCOURS_VISIBLE") == "1";

    // L'application jouée est en mode démo avec une base DB2 : mot de passe non vérifié, mais AI00F et sociétés contrôlés
    public static bool DemoAvecBase => Lire("NETPRINT_PARCOURS_DEMO") == "1";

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

// Parcours qui ne prouve quelque chose qu'en mode démo avec base DB2 (le mot de passe n'y est pas vérifié, ce qui laisse
// atteindre les contrôles suivants avec un profil fictif) : ignoré sans NETPRINT_PARCOURS_DEMO=1
public sealed class FactParcoursDemoAttribute : FactAttribute
{
    public FactParcoursDemoAttribute()
    {
        if (Environnement.Absent is { } raison) Skip = raison;
        else if (!Environnement.DemoAvecBase)
            Skip = "Parcours du mode démo avec base DB2 : lancer avec NETPRINT_PARCOURS_DEMO=1 (voir tests/NetPrint.Parcours/LISEZMOI.md).";
    }
}

namespace NetPrint.Socle.Session;

// Adresse de retour après une connexion (« retour » de /connexion, de /compte/entra…) : n'accepte qu'une adresse de
// l'application (« /ventes/devis »), jamais un autre site. Même règle que IsLocalUrl d'ASP.NET Core, en plus stricte :
// aucun caractère de contrôle ni blanc nulle part (le navigateur retire tabulations et sauts de ligne, « /\t/site » deviendrait
// « //site »), ni « // » ou « /\ » en tête.
public static class AdresseRetour
{
    public const string ParDefaut = "/";

    public static string Locale(string? retour) => EstLocale(retour) ? retour! : ParDefaut;

    // Adresse complète pour NavigationManager.NavigateTo (page Blazor rendue côté serveur) : ancrée sur la base de l'application.
    // Ne jamais retirer le « / » de tête pour en faire une adresse relative : « /http://autre.site » deviendrait absolue.
    public static string Absolue(string baseApplication, string? retour) => baseApplication.TrimEnd('/') + Locale(retour);

    public static bool EstLocale(string? adresse) =>
        !string.IsNullOrEmpty(adresse)
        && adresse[0] == '/'
        && !(adresse.Length > 1 && adresse[1] is '/' or '\\')
        && !adresse.Any(c => char.IsControl(c) || char.IsWhiteSpace(c));
}

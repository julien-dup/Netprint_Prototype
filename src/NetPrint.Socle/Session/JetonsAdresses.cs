using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace NetPrint.Socle.Session;

// =====================================================================
// Adresses protégées (décision de Julien du 27/11) : une adresse qui porte un identifiant (devis, commande, BL, facture,
// dossier, client…) ne circule jamais en clair. Elle devient « j/<jeton> » (écran) ou « api/j/<jeton> » (PDF, fichier),
// le jeton chiffrant la société, le profil et le chemin clair. Rien n'est stocké : le jeton est recalculé à chaque
// fois avec la clé de la protection des données d'ASP.NET (le trousseau du cookie de session, DataProtection:Dossier).
//   - un jeton modifié ou inventé ne se déchiffre pas ;
//   - un jeton d'une autre société ou d'un autre profil est refusé (pas d'échange de liens entre utilisateurs) ;
//   - ce qui suit le « ? » reste en clair (paramètres d'écran) ;
//   - le contrôle des droits de chaque écran et de chaque API (société, représentant limité…) reste la vraie barrière.
// Conversion des liens : NetPrint.Web (MainLayout pour la navigation interne, AdressesProtegeesWeb pour les requêtes HTTP).
// Règle des développements : docs/guide-technique/fondations/adresses-protegees.md.
// =====================================================================
public sealed class JetonsAdresses(IDataProtectionProvider fournisseur)
{
    public const string PrefixeEcran = "j/";
    public const string PrefixeApi = "api/j/";

    private readonly IDataProtector protecteur = fournisseur.CreateProtector("NetPrint.Adresses.v1");

    // Adresse relative claire (« ventes/devis/14119/0/1/C/saisie?mode=x ») → « j/<jeton>?mode=x » (« api/j/… » pour l'API)
    public string Proteger(UtilisateurConnecte u, string adresse)
    {
        var (chemin, suite) = Decouper(adresse);
        var jeton = protecteur.Protect($"{u.Societe}|{u.Profil.Trim().ToUpperInvariant()}|{chemin}");
        return (EstApi(chemin) ? PrefixeApi : PrefixeEcran) + jeton + suite;
    }

    // Adresse relative « j/<jeton>?x » ou « api/j/<jeton>?x » → adresse claire, si le jeton est valide et appartient à
    // l'utilisateur (société et profil) ; null sinon. Une adresse qui n'est pas protégée est rendue telle quelle.
    public string? Clair(UtilisateurConnecte u, string adresse)
    {
        if (Lire(adresse) is not { } a) return EstProtegee(adresse) ? null : adresse.TrimStart('/');
        return a.Societe == u.Societe && string.Equals(a.Profil, u.Profil.Trim(), StringComparison.OrdinalIgnoreCase)
            ? a.Chemin + Decouper(adresse).Suite : null;
    }

    // Adresse claire pour l'affichage et les comparaisons internes (module courant, onglet actif, journal) : sans contrôle
    // de l'utilisateur ; une adresse non protégée ou illisible est rendue telle quelle
    public string Lisible(string adresse) =>
        Lire(adresse) is { } a ? a.Chemin + Decouper(adresse).Suite : adresse.TrimStart('/');

    public static bool EstProtegee(string adresse)
    {
        var a = adresse.TrimStart('/');
        return a.StartsWith(PrefixeEcran, StringComparison.OrdinalIgnoreCase) || a.StartsWith(PrefixeApi, StringComparison.OrdinalIgnoreCase);
    }

    private sealed record Contenu(int Societe, string Profil, string Chemin);

    private Contenu? Lire(string adresse)
    {
        var (chemin, _) = Decouper(adresse);
        string jeton;
        if (chemin.StartsWith(PrefixeApi, StringComparison.OrdinalIgnoreCase)) jeton = chemin[PrefixeApi.Length..];
        else if (chemin.StartsWith(PrefixeEcran, StringComparison.OrdinalIgnoreCase)) jeton = chemin[PrefixeEcran.Length..];
        else return null;
        if (jeton == "" || jeton.Contains('/')) return null;
        try
        {
            var parties = protecteur.Unprotect(jeton).Split('|', 3);
            return parties.Length == 3 && int.TryParse(parties[0], out var societe) ? new Contenu(societe, parties[1], parties[2]) : null;
        }
        catch (CryptographicException)
        {
            return null;   // jeton modifié, inventé, ou chiffré avec une clé disparue
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static bool EstApi(string chemin) => chemin.StartsWith("api/", StringComparison.OrdinalIgnoreCase);

    // « /ventes/devis/1?x=2#y » → (« ventes/devis/1 », « ?x=2#y »)
    private static (string Chemin, string Suite) Decouper(string adresse)
    {
        var a = adresse.TrimStart('/');
        var i = a.IndexOfAny(['?', '#']);
        return i < 0 ? (a.TrimEnd('/'), "") : (a[..i].TrimEnd('/'), a[i..]);
    }
}

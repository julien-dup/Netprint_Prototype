using System.Data.Common;
using System.Data.Odbc;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace NetPrint.Socle.Donnees;

// Accès à la base DB2 de l'IBM i (ODBC IBM i Access) pendant la cohabitation.
// Chaîne de connexion : ConnectionStrings:Db2 (compte de service)
//   - en dev   : user secrets (même UserSecretsId que les essais GestionOutils : la chaîne est déjà là)
//   - sur IIS  : variable d'environnement du pool  ConnectionStrings__Db2
// Bibliothèque des données : Db2:Bibliotheque (NP11F par défaut).
//
// Règles :
//   * SQL toujours paramétré (« ? » + Parameters.Valeur dans l'ordre) ; jamais de valeur saisie concaténée.
//   * Seul le nom de bibliothèque est inséré dans le texte SQL : il vient de la configuration et est contrôlé.
//   * Ces classes ne s'utilisent que dans le dossier Donnees/ d'un module, jamais dans un écran.
public static partial class BaseDb2
{
    public const string NomChaine = "Db2";

    public static OdbcConnection Connexion(IConfiguration config) =>
        new(config.GetConnectionString(NomChaine)
            ?? throw new InvalidOperationException(
                $"Chaîne de connexion « {NomChaine} » absente (user secrets ou variable ConnectionStrings__{NomChaine})."));

    public static string Bibliotheque(IConfiguration config) => Bibliotheque(config["Db2:Bibliotheque"]);

    public static string Bibliotheque(string? valeur)
    {
        var bib = string.IsNullOrWhiteSpace(valeur) ? "NP11F" : valeur.Trim().ToUpperInvariant();
        return NomObjetIbmi().IsMatch(bib)
            ? bib
            : throw new InvalidOperationException($"Nom de bibliothèque DB2 invalide : « {valeur} ».");
    }

    // Paramètre positionnel (« ? ») : à ajouter dans l'ordre d'apparition dans la requête
    public static OdbcParameter Valeur(this OdbcParameterCollection parametres, object? valeur) =>
        parametres.AddWithValue($"p{parametres.Count + 1}", valeur ?? DBNull.Value);

    // Paramètre binaire (BLOB, ex. D50008.DEFILE) : envoyé en SQL_LONGVARBINARY
    public static OdbcParameter Binaire(this OdbcParameterCollection parametres, byte[] valeur)
    {
        var p = parametres.Add($"p{parametres.Count + 1}", OdbcType.Image, valeur.Length);
        p.Value = valeur;
        return p;
    }

    // Lecture : les zones alpha AS400 sont complétées par des blancs, on les enlève
    public static string Texte(this DbDataReader rd, int i) => rd.IsDBNull(i) ? "" : Convert.ToString(rd.GetValue(i))!.Trim();

    // Les zones numériques AS400 (étendues / packées) arrivent en decimal
    public static int Entier(this DbDataReader rd, int i) => rd.IsDBNull(i) ? 0 : Convert.ToInt32(rd.GetValue(i));

    public static decimal Nombre(this DbDataReader rd, int i) => rd.IsDBNull(i) ? 0m : Convert.ToDecimal(rd.GetValue(i));

    // Date AS400 éclatée en trois zones (année, mois, jour) ; null si vide ou invalide
    public static DateOnly? Date(int annee, int mois, int jour) =>
        annee is >= 1 and <= 9999 && mois is >= 1 and <= 12 && jour >= 1 && jour <= DateTime.DaysInMonth(annee, mois)
            ? new DateOnly(annee, mois, jour) : null;

    // Date stockée en un seul nombre AAAAMMJJ (ex. F6DATEE, DEDDEM) ; null si vide ou invalide
    public static DateOnly? DateAAAAMMJJ(int valeur) => Date(valeur / 10000, valeur / 100 % 100, valeur % 100);

    // Date au format AAAAMMJJ, pour comparer avec (ANNEE * 10000 + MOIS * 100 + JOUR) dans le SQL
    public static int AAAAMMJJ(DateOnly d) => d.Year * 10000 + d.Month * 100 + d.Day;

    // Filtres sur une date éclatée en trois zones. La comparaison calculée (ANNEE * 10000 + MOIS * 100 + JOUR) ne peut pas
    // s'appuyer sur un index : seule, elle fait lire toute la table. On lui ajoute la même borne sur l'année seule, qui ne
    // change pas le résultat et que les index commençant par société puis année servent (FAC080L3, EXP010L2, AB001L28,
    // D5000L5…). Deux paramètres par borne : l'année, puis la date AAAAMMJJ (BorneDate, BornesDate).
    public static string DateDepuis(string annee, string mois, string jour) =>
        $"({annee} >= ? AND {annee} * 10000 + {mois} * 100 + {jour} >= ?)";

    public static string DateJusqua(string annee, string mois, string jour) =>
        $"({annee} <= ? AND {annee} * 10000 + {mois} * 100 + {jour} <= ?)";

    public static string DateEntre(string annee, string mois, string jour) =>
        $"({annee} BETWEEN ? AND ? AND {annee} * 10000 + {mois} * 100 + {jour} BETWEEN ? AND ?)";

    // Paramètres de DateDepuis et de DateJusqua
    public static object?[] BorneDate(DateOnly d) => [d.Year, AAAAMMJJ(d)];

    // Paramètres de DateEntre ; une borne absente laisse ce côté ouvert
    public static object?[] BornesDate(DateOnly? du, DateOnly? au) =>
        [du?.Year ?? 0, au?.Year ?? 9999, du is { } d ? AAAAMMJJ(d) : 0, au is { } a ? AAAAMMJJ(a) : 99999999];

    // Vérifie le profil / mot de passe auprès de l'IBM i par une connexion ODBC d'essai.
    // Lève OdbcException si le profil ou le mot de passe est refusé (SQLSTATE 28xxx) ou si l'IBM i est injoignable.
    public static async Task VerifierProfilAsync(IConfiguration config, string profil, string motDePasse, CancellationToken ct = default)
    {
        var chaine = config.GetConnectionString(NomChaine)
            ?? throw new InvalidOperationException($"Chaîne de connexion « {NomChaine} » absente.");
        await using var essai = new OdbcConnection(ChaineAvecProfil(chaine, profil, motDePasse));
        await essai.OpenAsync(ct);
    }

    // Chaîne de connexion configurée, avec un autre profil et son mot de passe. Lue par OdbcConnectionStringBuilder (accolades,
    // doublons), mais réécrite paire par paire avec les règles ODBC et les mots-clés en majuscules : le builder les écrit en
    // minuscules (« system »), que le pilote IBM i Access ne reconnaît pas (« Missing system name needed for connection »).
    public static string ChaineAvecProfil(string chaine, string profil, string motDePasse)
    {
        var lue = new OdbcConnectionStringBuilder(chaine);
        string[] identifiants = ["UID", "PWD", "USER ID", "PASSWORD", "USERID"];
        var resultat = new System.Text.StringBuilder();
        foreach (string cle in lue.Keys)
        {
            var valeur = Convert.ToString(lue[cle]);
            if (string.IsNullOrEmpty(valeur) || identifiants.Contains(cle.ToUpperInvariant())) continue;
            var nom = cle.Equals("Driver", StringComparison.OrdinalIgnoreCase) ? "Driver"
                : cle.Equals("Dsn", StringComparison.OrdinalIgnoreCase) ? "DSN" : cle.ToUpperInvariant();
            System.Data.Common.DbConnectionStringBuilder.AppendKeyValuePair(resultat, nom, valeur, useOdbcRules: true);
        }
        System.Data.Common.DbConnectionStringBuilder.AppendKeyValuePair(resultat, "UID", profil, useOdbcRules: true);
        System.Data.Common.DbConnectionStringBuilder.AppendKeyValuePair(resultat, "PWD", motDePasse, useOdbcRules: true);
        return resultat.ToString();
    }

    [GeneratedRegex("^[A-Z#$@][A-Z0-9_#$@]{0,9}$")]
    private static partial Regex NomObjetIbmi();
}

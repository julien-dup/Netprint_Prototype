using System.Diagnostics;
using System.Reflection;

namespace NetPrint.Socle.Incidents;

// =====================================================================
// Lecture d'une exception pour le journal des incidents : l'erreur d'origine (exception la plus profonde), le premier
// endroit du code NetPrint dans la pile (méthode, fichier:ligne, grâce aux .pdb publiés avec l'application),
// le module de ce code et l'empreinte qui sert à regrouper les répétitions.
// =====================================================================
public static class AnalyseErreur
{
    public static Incident Creer(Exception? erreur, DateTimeOffset le, string numero, string origine)
    {
        var i = new Incident
        {
            Numero = numero,
            Le = le,
            Origine = origine,
            Machine = Environment.MachineName,
            Version = VersionApplication.Texte,
        };
        if (erreur is null) return i;

        var profonde = LaPlusProfonde(erreur);
        i.TypeErreur = profonde.GetType().Name;
        i.MessageErreur = profonde.Message;
        var (lieu, espace) = PremierLieuNetPrint(profonde) ?? PremierLieuNetPrint(erreur) ?? ("", "");
        i.Lieu = lieu;
        i.Module = Module(espace);
        i.Pile = erreur.ToString();
        i.Empreinte = Empreinte(i);
        return i;
    }

    // Même type d'erreur au même endroit (ou, sans endroit connu, même message) = même incident répété
    public static string Empreinte(Incident i) =>
        $"{i.TypeErreur}@{(i.Lieu.Length > 0 ? i.Lieu : Tronquer(i.MessageErreur.Length > 0 ? i.MessageErreur : i.Message, 120))}";

    // « NetPrint.Modules.Ventes.Moteur » → « Ventes » ; « NetPrint.Noyau.Tiers » → « Noyau » ; « NetPrint.Web.Commun » → « Web »
    public static string Module(string espaceOuCategorie)
    {
        var parties = espaceOuCategorie.Split('.');
        if (parties.Length < 2 || parties[0] != "NetPrint") return "";
        return parties[1] == "Modules" && parties.Length > 2 ? parties[2] : parties[1];
    }

    public static Exception LaPlusProfonde(Exception e)
    {
        while (e.InnerException is { } interne) e = interne;
        return e;
    }

    // Premier cadre de la pile dont la classe est dans un espace de noms NetPrint : « Classe.Méthode (Fichier.cs:ligne) »
    public static (string Lieu, string Espace)? PremierLieuNetPrint(Exception e)
    {
        var cadres = new StackTrace(e, true).GetFrames();
        foreach (var cadre in cadres)
        {
            var methode = cadre.GetMethod();
            var type = methode?.DeclaringType;
            if (methode is null || type is null) continue;

            // Méthodes async et lambdas : la classe générée (<Méthode>d__12, <>c__DisplayClass5_0) est imbriquée
            // dans la vraie classe, et le vrai nom de méthode est entre chevrons
            var nomMethode = methode.Name;
            if (type.Name.StartsWith('<') && type.DeclaringType is { } englobante)
            {
                var n = EntreChevrons(type.Name);
                if (n.Length == 0) n = EntreChevrons(nomMethode);
                if (n.Length > 0) nomMethode = n;
                type = englobante;
            }
            else if (nomMethode.StartsWith('<'))
            {
                var n = EntreChevrons(nomMethode);
                if (n.Length > 0) nomMethode = n;
            }

            var espace = type.Namespace ?? "";
            if (!espace.StartsWith("NetPrint", StringComparison.Ordinal)) continue;

            var fichier = cadre.GetFileName();
            var ou = string.IsNullOrEmpty(fichier) ? "" : $" ({NomFichier(fichier)}:{cadre.GetFileLineNumber()})";
            return ($"{type.Name}.{nomMethode}{ou}", espace);
        }
        return null;
    }

    // Les .pdb gardent le chemin Windows du poste qui a compilé : on n'en garde que le nom, quel que soit le système
    private static string NomFichier(string chemin)
    {
        var i = chemin.LastIndexOfAny(['\\', '/']);
        return i >= 0 ? chemin[(i + 1)..] : chemin;
    }

    private static string EntreChevrons(string s)
    {
        var debut = s.IndexOf('<');
        var fin = debut >= 0 ? s.IndexOf('>', debut + 1) : -1;
        return fin > debut + 1 ? s[(debut + 1)..fin] : "";
    }

    private static string Tronquer(string s, int max) => s.Length <= max ? s : s[..max];
}

// Version qui tournait : commit compilé (ajouté par le SDK .NET à la version informative quand on compile depuis le
// dépôt git) et date de compilation de l'application. Les modifications non commitées ne sont pas visibles ici.
public static class VersionApplication
{
    public static string Texte { get; } = Lire();

    private static string Lire()
    {
        try
        {
            var a = Assembly.GetEntryAssembly() ?? typeof(VersionApplication).Assembly;
            var info = a.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
            var plus = info.IndexOf('+');
            var commit = plus >= 0 ? info[(plus + 1)..] : "";
            if (commit.Length > 7) commit = commit[..7];
            var compile = string.IsNullOrEmpty(a.Location) ? "" : File.GetLastWriteTime(a.Location).ToString("dd/MM/yyyy HH:mm");
            return (commit.Length > 0 ? $"commit {commit}" : "commit inconnu")
                   + (compile.Length > 0 ? $", compilé le {compile}" : "");
        }
        catch (Exception)
        {
            return "version inconnue";
        }
    }
}

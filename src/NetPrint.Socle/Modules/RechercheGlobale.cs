using System.Globalization;
using System.Text;

namespace NetPrint.Socle.Modules;

// Recherche unique de la barre d'application (lot Portail-b). Chaque module qui sait retrouver ses fiches
// par numéro s'enregistre comme IRechercheModule (services.AddScoped<IRechercheModule, …>() dans son AddModuleXxx) ;
// NetPrint.Web interroge tous les modules (page /recherche) :
//   - un nombre est cherché partout (devis, dossier / commande, BL, facture) : une seule fiche → ouverte directement ;
//   - un texte est cherché dans les noms de clients : pour chacun, liens vers les listes des modules filtrées sur lui.
public interface IRechercheModule
{
    // Fiches de ce numéro visibles par l'utilisateur (représentant imposé respecté) ; vide si aucune
    Task<IReadOnlyList<Correspondance>> RechercherNumeroAsync(int numero, CancellationToken ct = default);

    // Listes du module filtrées sur un client (compte général + compte auxiliaire)
    IReadOnlyList<LienClient> LiensClient(int compteGeneral, int compteClient);
}

// Ordre : rang du type dans le flux (devis 1, commande 2, BL 6, facture 8 : Ordre des DescriptionModule) ;
// Type : « Devis », « Commande », « BL », « Facture », « Avoir » ; Url relative (sans « / » de tête)
public sealed record Correspondance(int Ordre, string Type, string Libelle, string Detail, string Url, DateOnly? Date = null);

public sealed record LienClient(int Ordre, string Icone, string Libelle, string Url);

public enum NatureRecherche { Vide, Numero, Nom }

// Saisie analysée : « 12345 », « 68916/9 » ou « 12345-1 » → numéro (chiffres de tête) ; sinon texte (nom de client)
public sealed record SaisieRecherche(NatureRecherche Nature, int Numero, string Texte)
{
    public const int LongueurMiniNom = 2;

    public static SaisieRecherche Analyser(string? saisie)
    {
        var texte = (saisie ?? "").Trim();
        if (texte.Length == 0) return new(NatureRecherche.Vide, 0, "");
        var chiffres = 0;
        while (chiffres < texte.Length && char.IsAsciiDigit(texte[chiffres])) chiffres++;
        var finNumero = chiffres == texte.Length || texte[chiffres] is '/' or '-';
        if (chiffres is > 0 and <= 9 && finNumero
            && int.TryParse(texte[..chiffres], NumberStyles.None, CultureInfo.InvariantCulture, out var numero) && numero > 0)
            return new(NatureRecherche.Numero, numero, texte);
        if (chiffres > 0 && finNumero) return new(NatureRecherche.Vide, 0, texte);   // 0 ou plus de 9 chiffres
        return texte.Length < LongueurMiniNom ? new(NatureRecherche.Vide, 0, texte) : new(NatureRecherche.Nom, 0, texte);
    }
}

public static class RechercheGlobale
{
    // Clients affichés au plus pour un nom (au-delà : affiner la saisie)
    public const int MaximumClients = 50;

    // Ordre du flux, puis la plus récente d'abord, puis libellé
    public static IReadOnlyList<Correspondance> Trier(IEnumerable<Correspondance> correspondances) =>
        correspondances.OrderBy(c => c.Ordre).ThenByDescending(c => c.Date ?? DateOnly.MinValue)
            .ThenBy(c => c.Libelle, StringComparer.OrdinalIgnoreCase).ToList();

    // Une seule fiche trouvée : elle est ouverte directement
    public static string? OuvertureDirecte(IReadOnlyList<Correspondance> correspondances) =>
        correspondances.Count == 1 ? correspondances[0].Url : null;

    // ------------------------------------------------------------------
    // Lot Portail-c : modules trouvés par la recherche du haut (liste pendant la frappe et page /recherche).
    // Chaque mot saisi doit commencer un mot du nom, du domaine, du code ou de la description du module (accents et
    // casse ignorés ; la partie « À venir » de la description n'est pas cherchée). Rang : sigle du nom (« BL » →
    // Bons de livraison), puis tous les mots dans le nom, puis le reste ; ensuite ordre des domaines et des modules.
    public const int MaximumModules = 6;

    public static IReadOnlyList<DescriptionModule> RechercherModules(IEnumerable<DescriptionModule> modules, string? saisie,
        int maximum = MaximumModules)
    {
        var analyse = SaisieRecherche.Analyser(saisie);
        if (analyse.Nature != NatureRecherche.Nom) return [];
        var mots = Mots(analyse.Texte);
        if (mots.Count == 0) return [];
        return modules
            .Select(m => (Module: m, Rang: RangModule(m, mots)))
            .Where(x => x.Rang >= 0)
            .OrderBy(x => x.Rang)
            .ThenBy(x => DomainesModule.Rang(DomainesModule.De(x.Module)))
            .ThenBy(x => x.Module.Ordre)
            .ThenBy(x => x.Module.Nom, StringComparer.CurrentCulture)
            .Take(maximum)
            .Select(x => x.Module)
            .ToList();
    }

    private static readonly HashSet<string> MotsVides = ["de", "des", "du", "d", "a", "la", "le", "les", "l", "et", "en", "au", "aux"];

    private static int RangModule(DescriptionModule module, IReadOnlyList<string> mots)
    {
        var nom = Mots(module.Nom);
        if (mots.Count == 1 && mots[0].Length >= 2 && Sigle(nom) == mots[0]) return 0;
        if (Couvre(nom, mots)) return 1;
        var description = Normaliser(module.Description);
        var aVenir = description.IndexOf("a venir", StringComparison.Ordinal);
        if (aVenir >= 0) description = description[..aVenir];
        var tous = nom.Concat(Mots(module.Domaine)).Concat(Mots(module.Code)).Concat(Decouper(description)).ToList();
        return Couvre(tous, mots) ? 2 : -1;
    }

    private static bool Couvre(IReadOnlyList<string> texte, IReadOnlyList<string> mots) =>
        mots.All(s => texte.Any(t => t.StartsWith(s, StringComparison.Ordinal)));

    private static string Sigle(IEnumerable<string> mots) =>
        string.Concat(mots.Where(m => !MotsVides.Contains(m)).Select(m => m[0]));

    private static List<string> Mots(string? texte) => Decouper(Normaliser(texte));

    // Minuscules sans accents
    private static string Normaliser(string? texte)
    {
        var decompose = (texte ?? "").Normalize(NormalizationForm.FormD);
        var resultat = new StringBuilder(decompose.Length);
        foreach (var c in decompose)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) resultat.Append(char.ToLowerInvariant(c));
        return resultat.ToString();
    }

    private static List<string> Decouper(string texte)
    {
        var mots = new List<string>();
        var courant = new StringBuilder();
        foreach (var c in texte)
        {
            if (char.IsLetterOrDigit(c)) courant.Append(c);
            else if (courant.Length > 0) { mots.Add(courant.ToString()); courant.Clear(); }
        }
        if (courant.Length > 0) mots.Add(courant.ToString());
        return mots;
    }

    public static string UrlPage(string saisie) => "recherche?q=" + Uri.EscapeDataString(saisie.Trim());

    public static string UrlListeClient(string liste, int compteGeneral, int compteClient) =>
        $"{liste.Trim('/')}?gen={compteGeneral}&cli={compteClient}";
}

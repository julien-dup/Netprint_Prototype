using System.Text;

namespace NetPrint.Noyau.Canevas;

// =====================================================================
// Canevas de texte paramétrés (ARC010F / ARC015F) : lignes de 74 colonnes avec des variables « $CODE » (ou « £CODE ») et le
// repositionnement « § », par type de produit, catégorie, sous-catégorie, chapitre et langue. Partagés par l'ARC des commandes
// (ARC105P, chapitres 1, 2, 5, A) et le texte libre d'un dossier de fabrication (DOS596, chapitre 9). Chaque module fournit
// ses variables ; ici le décodage et la recherche élargie du canevas ; la lecture est dans CanevasTexteDb2.
// =====================================================================
// TypeLigne : ARC015F.ARTLIG (« E » : ligne répétée par élément du dossier, DOS596) ; Gras : ARDB = O
public sealed record LigneCanevas(string TypeProduit, string Categorie, string SousCategorie, string Chapitre, string Langue, int Numero,
    string Texte, bool Gras, string TypeLigne = "");

public sealed record LigneDecodee(string Texte, bool Gras);

public static class CanevasTexte
{
    public const int Largeur = 74;

    // « $CODE » (ou « £CODE ») remplacé par sa valeur ; le code lu fait 4 caractères (un code de 3 lettres absorbe le caractère qui
    // suit, comme ARC105P) ; un code inconnu est supprimé. « § » reprend l'écriture à sa colonne dans le canevas (réalignement après
    // une valeur longue). 74 colonnes au plus.
    public static string Decoder(string ligne, IReadOnlyDictionary<string, string> variables) =>
        Decoder(ligne, (code, _) => variables.TryGetValue(code, out var valeur) ? valeur : null);

    // Variante où la valeur dépend du signe (DOS596 : « $ » longueur fixe, « £ » blancs de fin retirés) : valeur(code, livre) avec
    // livre = true pour « £ », null si le code est inconnu ; placee(code, colonne) reçoit la colonne (base 0) où la valeur est écrite
    public static string Decoder(string ligne, Func<string, bool, string?> valeur, Action<string, int>? placee = null)
    {
        var sortie = new StringBuilder();
        for (var i = 0; i < ligne.Length; i++)
        {
            var c = ligne[i];
            if (c is '$' or '£' && i + 1 < ligne.Length)
            {
                var code = ligne.Substring(i + 1, Math.Min(4, ligne.Length - i - 1));
                if (valeur(code.Trim(), c == '£') is { } v)
                {
                    placee?.Invoke(code.Trim(), sortie.Length);
                    sortie.Append(v);
                }
                i += code.Length;
                continue;
            }
            if (c == '§')
            {
                if (sortie.Length > i) sortie.Length = i;
                else sortie.Append(' ', i - sortie.Length);
                continue;
            }
            sortie.Append(c);
        }
        var texte = sortie.ToString().TrimEnd();
        return texte.Length > Largeur ? texte[..Largeur] : texte;
    }

    // Lignes d'un chapitre décodées ; blancs de début et de fin retirés, suites de lignes vides réduites à une
    public static List<LigneDecodee> Chapitre(IEnumerable<LigneCanevas> canevas, string chapitre, IReadOnlyDictionary<string, string> variables)
    {
        var lignes = canevas.Where(l => l.Chapitre == chapitre).OrderBy(l => l.Numero)
            .Select(l => new LigneDecodee(Decoder(l.Texte, variables), l.Gras)).ToList();
        var resultat = new List<LigneDecodee>();
        foreach (var l in lignes)
            if (l.Texte != "" || resultat.Count > 0 && resultat[^1].Texte != "") resultat.Add(l);
        while (resultat.Count > 0 && resultat[^1].Texte == "") resultat.RemoveAt(resultat.Count - 1);
        return resultat;
    }

    // Canevas d'un chapitre : recherche élargie d'ARC105P (DOS596 a la sienne, sans l'étape « catégorie seule » : voir
    // PropositionTexteLibre dans le module Production) (type, catégorie, sous-catégorie → … → tout à blanc), dans la langue du
    // client puis en français (langue à blanc)
    public static List<LigneCanevas> Rechercher(IReadOnlyList<LigneCanevas> tous, string typeProduit, string categorie, string sousCategorie,
        string langue, string chapitre)
    {
        (string, string, string)[] cles =
            [(typeProduit, categorie, sousCategorie), (typeProduit, categorie, ""), (typeProduit, "", ""), ("", categorie, ""), ("", "", "")];
        foreach (var lang in langue == "" ? [""] : new[] { langue, "" })
            foreach (var (t, c, s) in cles)
            {
                var lignes = tous.Where(x => x.Chapitre == chapitre && x.Langue == lang && x.TypeProduit == t && x.Categorie == c && x.SousCategorie == s).ToList();
                if (lignes.Count > 0) return lignes;
            }
        return [];
    }
}

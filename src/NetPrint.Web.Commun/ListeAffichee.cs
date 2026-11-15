namespace NetPrint.Web.Commun;

// Liste donnée à <Virtualize> par un écran de liste : la collection affichée est gardée tant que ni le résultat chargé ni le tri
// ne changent. Sans cela, un tri en mémoire est refait à chaque rendu (chaque clic de sélection) sur les 10 000 lignes du
// garde-fou, et <Virtualize> reçoit à chaque fois une nouvelle collection.
//
// Usage dans un écran :
//   private readonly ListeAffichee affichage = new();
//   <Virtualize Items="affichage.Pour(resultat.Lignes)" ... />
//   <Virtualize Items="affichage.Pour(resultat.Lignes, (tri, descendant), Trier)" ... />
public sealed class ListeAffichee
{
    private object? source;
    private object? cle;
    private object liste = Array.Empty<object>();

    // lignes : le résultat chargé (remplacé, jamais modifié en place, à chaque recherche) ;
    // cleTri : ce qui décide de l'ordre (colonne et sens) ; tri : l'ordre à appliquer, absent = ordre du résultat.
    public ICollection<T> Pour<T>(IReadOnlyList<T>? lignes, object? cleTri = null, Func<IReadOnlyList<T>, IEnumerable<T>>? tri = null)
    {
        if (ReferenceEquals(source, lignes) && Equals(cle, cleTri) && liste is ICollection<T> gardee) return gardee;
        ICollection<T> nouvelle = lignes is null ? [] : tri is null ? lignes as ICollection<T> ?? [.. lignes] : [.. tri(lignes)];
        (source, cle, liste) = (lignes, cleTri, nouvelle);
        return nouvelle;
    }
}

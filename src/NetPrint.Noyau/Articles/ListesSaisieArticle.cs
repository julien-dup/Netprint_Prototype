using NetPrint.Noyau.Unites;

namespace NetPrint.Noyau.Articles;

// Listes de la saisie d'un article (FEN_SaisieArticle) : unités de vente (liste commune AA00083 « UV » : codes de 2 caractères
// avec libellé, sans « le tout »), codes douaniers (DDVLLSP, liste 116 « HS CODE »), listes fixes du WinDev (unité de
// conditionnement, expression des tranches de quantité, plan de palettisation, unité du format, gestion par unité)
public sealed record ListesSaisieArticle(IReadOnlyList<UniteDeVente> UnitesVente, IReadOnlyList<CodeLibelleArticle> CodesDouaniers)
{
    public static readonly IReadOnlyList<CodeLibelleArticle> UnitesConditionnement =
    [
        new("B", "Bobine(s)"), new("C", "Carton(s)"), new("F", "Filtainer"), new("P", "Paquet(s)"), new("Q", "Palette(s)"),
        new("R", "Rouleau(x)"), new("S", "Sans conditionnement"), new("T", "Barquette(s)"),
    ];

    public static readonly IReadOnlyList<CodeLibelleArticle> ExpressionsTranches = [new("E", "Exemplaire"), new("C", "Conditionnement")];

    public static readonly IReadOnlyList<string> PlansPalettisation = ["", "A", "B", "C", "D", "E", "F", "G", "H"];

    public static readonly IReadOnlyList<CodeLibelleArticle> UnitesFormat = [new("", ""), new("M", "Millimètres"), new("P", "Pouces")];

    public static readonly IReadOnlyList<CodeLibelleArticle> GestionsUnite = [new("", "Aucune"), new("1", "SSCC - BL auto"), new("2", "Palette - BL manuel")];
}

public sealed record CodeLibelleArticle(string Code, string Libelle);

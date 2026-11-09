namespace NetPrint.Noyau.Articles;

// Listes de la saisie d'un article (FEN_SaisieArticle) : unités de vente (AA00083 « UV », sans « le tout » ni « . » « .. »),
// codes douaniers (DDVLLSP, liste 116 « HS CODE »), listes fixes du WinDev (unité de conditionnement, expression des
// tranches de quantité, plan de palettisation, unité du format)
public sealed record ListesSaisieArticle(IReadOnlyList<string> UnitesVente, IReadOnlyList<CodeLibelleArticle> CodesDouaniers)
{
    public static readonly IReadOnlyList<CodeLibelleArticle> UnitesConditionnement =
    [
        new("B", "Bobine(s)"), new("C", "Carton(s)"), new("F", "Filtainer"), new("P", "Paquet(s)"), new("Q", "Palette(s)"),
        new("R", "Rouleau(x)"), new("S", "Sans conditionnement"), new("T", "Barquette(s)"),
    ];

    public static readonly IReadOnlyList<CodeLibelleArticle> ExpressionsTranches = [new("E", "Exemplaire"), new("C", "Conditionnement")];

    public static readonly IReadOnlyList<string> PlansPalettisation = ["", "A", "B", "C", "D", "E", "F", "G", "H"];

    public static readonly IReadOnlyList<CodeLibelleArticle> UnitesFormat = [new("", ""), new("M", "Millimètres"), new("P", "Pouces")];
}

public sealed record CodeLibelleArticle(string Code, string Libelle);

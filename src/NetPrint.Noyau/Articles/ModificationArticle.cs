namespace NetPrint.Noyau.Articles;

// =====================================================================
// Modification d'un article (FEN_SaisieArticle, traitement 2), partie identité et vente : zones saisies, et valeurs lues à
// l'ouverture (Origine) qui servent de verrou optimiste (R22 : remplace PRTLCK). Ne sont pas modifiables ici : le type,
// le type de facturation, la famille et la sous-famille (R6), le client, les parties stock, conditionnement et production.
// =====================================================================
public sealed class ModificationArticle
{
    public string Article { get; init; } = "";
    public string Indice { get; init; } = "";
    public string Designation { get; set; } = "";
    public string ReferenceImprimee { get; set; } = "";
    public string ReferenceColorimetrie { get; set; } = "";
    public string Unite { get; set; } = "";
    public decimal PrixVente { get; set; }
    public decimal PrixRevient { get; set; }
    public DateOnly? DatePrixRevient { get; set; }
    // Date lue à l'ouverture (null aussi pour une date invalide en base) : si elle n'est pas changée, la base n'est pas réécrite
    public DateOnly? DatePrixRevientLue { get; init; }
    public string CodeStat1 { get; set; } = "";
    public string CodeStat2 { get; set; } = "";
    public string CodeStat3 { get; set; } = "";
    public string[] Classements { get; set; } = ["", "", "", "", ""];
    public string Norme { get; set; } = "";
    public string Ean { get; set; } = "";
    public string AutreCode { get; set; } = "";
    public string CodeDouanier { get; set; } = "";
    public string Marche { get; set; } = "";
    // Une ligne par ligne de description (19 au plus, 40 caractères chacune)
    public string DescriptionCommerciale { get; set; } = "";
    public string DescriptionTechnique { get; set; } = "";

    // Valeurs en base à l'ouverture : la mise à jour n'aboutit que si elles n'ont pas changé entre-temps
    public IReadOnlyDictionary<string, object?> Origine { get; init; } = new Dictionary<string, object?>();

    public static readonly int LignesDescription = 19;
    public static readonly int LargeurDescription = 40;

    public static IReadOnlyList<string> Lignes(string texte) => texte.Replace("\r", "").Split('\n');
}

// Droits PRT000P1 du programme SPF010 (R3) : le profil prime sur son groupe ; « ** » interdit ; sans paramétrage, tout est permis
public sealed record DroitsArticle(bool Creation, bool Modification, bool Cloture)
{
    public static readonly DroitsArticle Tous = new(true, true, true);

    // AOPT01 total, AOPT02 création, AOPT03 modification, AOPT04 suppression (ici : clôture)
    public static DroitsArticle Lire(IReadOnlyList<string>? options)
    {
        if (options is null) return Tous;
        bool Permis(int i) => options[0] != "**" && (options.Count <= i || options[i] != "**");
        return new(Permis(1), Permis(2), Permis(3));
    }
}

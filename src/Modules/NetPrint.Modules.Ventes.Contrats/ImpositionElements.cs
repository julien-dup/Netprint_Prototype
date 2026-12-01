namespace NetPrint.Modules.Ventes.Contrats;

// =====================================================================
// Imposition d'un élément par le moteur du devis (SPMACH, SPIMPF, SPIMPC, SPRCPA de DEV100), pour les autres modules : les
// dossiers de fabrication (DOS520, lot P3b) reprennent les mêmes sous-programmes que DEV100. Un seul moteur, dans Ventes.
//   - format de tirage par défaut et contraintes techniques de la machine, format ouvert (calculé par le type de pli s'il
//     n'est pas saisi en plat), nombre de poses, recherche du papier le plus adéquat de la sorte, refente ;
//   - contrôles de SPCTR4 avant l'imposition (pages, fond perdu O / N, dépassant D / G) ;
//   - l'imposition n'est refaite que si une zone qu'elle lit a changé depuis « Avant » (zones au dernier enregistrement).
// =====================================================================
public interface IImpositionElements
{
    Task<ResultatImpositionElement> ImposerAsync(ProduitImpose produit, ZonesElementImpose element, ZonesElementImpose? avant,
        CancellationToken ct = default);

    // Présentation des éléments du produit, comme l'onglet Éléments de la saisie du devis (même référentiel, mêmes règles
    // d'affichage du type de produit AA0002) : un écran d'éléments de dossier se présente alors comme celui du devis
    Task<PresentationElements> PresentationAsync(ProduitImpose produit, CancellationToken ct = default);
}

// Zones affichées selon le type de produit (VDIDEM / VDPAGE / VDPLI « N » = masquée, TPOPT1 3e car. = 3e côté), libellé du
// format fini (TPLBFF), « Coupé en » calculé par l'imposition (méthode d'imposition « 1 »), unité des hauteurs (« P » = pouces) ;
// listes de choix : types de pli (table TL) et machines de tirage (C800F, code · nom) ; valeurs d'un nouvel élément (SPAVDF de
// DOS520 : VDPROV, VAIDEM, VANBPA, VATYPL ; 0 ou blanc = pas de valeur du type de produit)
public sealed record PresentationElements(
    string LibelleFormatFini, bool AfficheElementsIdentiques, bool AfficheNombrePages, bool AfficheTypePli, bool Affiche3emeCote,
    bool CoupeEnCalcule, bool HauteursEnPouces, IReadOnlyList<(string Code, string Libelle)> TypesPli,
    IReadOnlyList<(string Code, string Libelle)> Machines, string ProvenanceDefaut = "", int ElementsIdentiquesDefaut = 0,
    int PagesDefaut = 0, string PliDefaut = "")
{
    public static readonly PresentationElements ParDefaut = new("Fini", true, true, true, false, false, false, [], []);
}

// Produit fabriqué : catégorie (type de produit AA0009, paramètres AA0002), unité des hauteurs (CCODHT « P » = pouces),
// format fini de l'en-tête (repris quand celui de l'élément est nul)
public sealed record ProduitImpose(string Categorie, string CodeHauteur, decimal LargeurFini, decimal HauteurFini, decimal Cote3Fini);

// Zones de l'élément lues et écrites par l'imposition (AB003 pour un dossier, D60001 pour un devis)
public sealed record ZonesElementImpose
{
    public decimal LargeurFini { get; init; }
    public decimal HauteurFini { get; init; }
    public decimal Cote3Fini { get; init; }
    public decimal LargeurOuvert { get; init; }
    public decimal HauteurOuvert { get; init; }
    public decimal LargeurTirage { get; init; }
    public decimal HauteurTirage { get; init; }
    public decimal LargeurPapier { get; init; }
    public decimal HauteurPapier { get; init; }
    public int CodePapier { get; init; }              // 0 = à rechercher, 999999 = non codé
    public int Poses { get; init; }
    public int PosesLargeur { get; init; }
    public int PosesHauteur { get; init; }
    public string TypeBascule { get; init; } = "";
    public string Sens { get; init; } = "";
    public int CouleursRecto { get; init; }
    public int CouleursVerso { get; init; }
    public int CouleursBascule { get; init; }
    public int PlaquesDifferentes { get; init; }
    public int CouleursDifferentes { get; init; }
    public int NbFeuilles { get; init; }
    public string FeuilleOuBobine { get; init; } = "";
    public string Sorte { get; init; } = "";
    public string SousSorte { get; init; } = "";
    public string Bck { get; init; } = "";
    public int Grammage { get; init; }
    public string Coloris { get; init; } = "";
    public string Provenance { get; init; } = "";
    public string FondPerdu { get; init; } = "";
    public decimal TailleFondPerdu { get; init; }
    public string TypePli { get; init; } = "";
    public int Pages { get; init; }
    public string Depassant { get; init; } = "";
    public decimal TailleDepassant { get; init; }
    public int BordFeuille { get; init; }
    public int PrisePince { get; init; }
    public int FinPression { get; init; }
    public string Machine { get; init; } = "";        // « *** » = sans impression
}

// Zones après l'imposition (reportées même en cas d'erreur, comme l'écran de DEV100) ; Erreur null si l'imposition est correcte ;
// Papier : papier codé trouvé par la recherche (sinon null)
public sealed record ResultatImpositionElement(ZonesElementImpose Zones, string? Erreur, PapierImpose? Papier, bool Refaite);

public sealed record PapierImpose(int Code, string Sorte, string SousSorte, string Bck, string FeuilleOuBobine, int Grammage, string Coloris,
    int Laize, int Hauteur, int Fournisseur);

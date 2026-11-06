namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Création d'un devis à partir d'une fiche modèle (lot S5b), d'après SPCREmod de DEV100 (l. 10690) :
//   - en-tête MOD010 (premier indice du modèle, comme le CHAIN sur la clé partielle société + modèle) : catégorie,
//     sous-catégorie, désignations, format fini, code hauteur (celui du type de produit s'il est à blanc) ; n° du modèle
//     dans DEMODP ; client seulement (SPCREmod remet le prospect à zéro) ;
//   - éléments MOD020 (lignes < 31) : SPAVDF puis papier (code, sorte, sous-sorte, coloris, grammage, laize, hauteur ;
//     feuille si hauteur > 0, sinon bobine), couleurs et codes couleur, format fini, outil, pages (1 au moins), machine ;
//   - outil renseigné (FOU001F1) : machine de l'outil si celle du modèle est à blanc, poses = poses en laize × poses au
//     développement, laize de tirage = laize utile + 2 bords de feuille (MTBOFL de la machine), hauteur de tirage =
//     poses au développement × pas.
// Le prix du papier codé est ensuite lu dans le fichier papier (SPRPAP, TFP à '0'), comme pour un élément saisi.
// ÉCART : modèle inexistant : DEV100 enchaîne sur une création vierge (SPCRED) ; ici, message.
// =====================================================================

// Fiche outil (FOU001P) : OPOLZE, OPODVL, OLZUTI, OPAS, OMAC
public sealed record OutilModele(int PosesLaize, int PosesDeveloppement, int LaizeUtile, decimal Pas, string Machine);

// Ligne MOD020
public sealed record ElementModele(
    int Ligne, int Papier, string Designation, string Sorte, string SousSorte, string Coloris, int Grammage,
    int LaizePapier, int HauteurPapier, int CouleursRecto, int CouleursVerso, int CouleursBascule,
    string CodeCouleurRecto, string CodeCouleurVerso, decimal LargeurFini, decimal HauteurFini, decimal Cote3Fini,
    int Outil, int Pages, string Machine, OutilModele? FicheOutil = null);

// En-tête MOD010 et ses éléments
public sealed record ModeleDevis(
    int Numero, string Indice, string Categorie, string SousCategorie, string Designation1, string Designation2,
    decimal LargeurFini, decimal HauteurFini, decimal Cote3Fini, string CodeHauteur, IReadOnlyList<ElementModele> Elements);

// Zones d'un élément calculées par SPCREmod (null = valeur de l'élément vierge gardée)
public sealed record ZonesElementModele(string Machine, string FeuilleOuBobine, int Pages, int? Poses, decimal? LargeurTirage,
    decimal? HauteurTirage);

public static class CreationModele
{
    // null si la création depuis le modèle est possible
    public static string? Controler(ModeleDevis? m, int numero, DemandeCreation d)
    {
        if (m is null) return $"Modèle {numero} inexistant (MOD010)";
        if (d.TypeCout == "T" || d.Client == 0)
            return "Création depuis un modèle : un client est obligatoire (ni prospect ni devis type, comme SPCREmod)";
        if (m.Elements.Count == 0) return $"Le modèle {numero} n'a aucun élément (MOD020)";
        return null;
    }

    // Demande de l'écran 0 complétée par le modèle (catégorie et sous-catégorie du modèle)
    public static DemandeCreation Demande(DemandeCreation d, ModeleDevis m) =>
        d with { Categorie = m.Categorie.Trim().ToUpperInvariant(), SousCategorie = m.SousCategorie.Trim().ToUpperInvariant(), Prospect = 0 };

    // Colonnes D5000F reprises du modèle (remplacent celles de CreationDevis.Entete)
    public static Dictionary<string, object> Entete(ModeleDevis m)
    {
        var v = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["DEDES1"] = m.Designation1.Trim(), ["DEDES2"] = m.Designation2.Trim(),
            ["DELRFF"] = m.LargeurFini, ["DEHAFF"] = m.HauteurFini, ["DE3CFF"] = m.Cote3Fini,
            ["DEMODP"] = m.Numero,
        };
        // MCODHT, sinon VDCODH (déjà dans les valeurs de CreationDevis.Entete)
        if (m.CodeHauteur.Trim() != "") v["DECODH"] = m.CodeHauteur.Trim().ToUpperInvariant();
        return v;
    }

    // SPCREmod : machine, feuille / bobine, pages, et, si l'outil est trouvé, poses et format de tirage.
    // bordDeFeuille : MTBOFL de la machine (AA000J), 0 si elle n'existe pas.
    public static ZonesElementModele Element(ElementModele l, Func<string, int> bordDeFeuille)
    {
        var machine = l.Machine.Trim().ToUpperInvariant();
        int? poses = null;
        decimal? largeur = null, hauteur = null;
        if (l.Outil > 0 && l.FicheOutil is { } o)
        {
            if (machine == "") machine = o.Machine.Trim().ToUpperInvariant();
            poses = o.PosesLaize * o.PosesDeveloppement % 1000;                     // E4POSE 3,0
            var bord = bordDeFeuille(machine);
            largeur = ((o.LaizeUtile + bord) % 10000 + bord) % 10000;               // E4LRFT 4,0 : deux ADD
            hauteur = decimal.Truncate(o.PosesDeveloppement * o.Pas) % 10000;        // E4HAFT 4,0
        }
        return new ZonesElementModele(machine, l.HauteurPapier > 0 ? "F" : "B", l.Pages == 0 ? 1 : l.Pages % 1000, poses, largeur, hauteur);
    }

    // Colonnes écrites à la création de la ligne de l'élément (non gérées par la saisie) : codes couleur (D60001) et
    // outil (D6001C)
    public static Dictionary<string, object> Colonnes(ElementModele l) => new(StringComparer.OrdinalIgnoreCase)
    {
        ["DDCCR"] = l.CodeCouleurRecto.Trim(), ["DDCCV"] = l.CodeCouleurVerso.Trim(), ["DDNOUT"] = l.Outil,
    };
}

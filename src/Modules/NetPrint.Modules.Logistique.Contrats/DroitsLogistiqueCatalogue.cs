using NetPrint.Socle.Droits;

namespace NetPrint.Modules.Logistique.Contrats;

// Droits de la logistique (service unique de droits, IDroits du Noyau), un jeu par module du portail.
// Traduction vers l'ancien système (PRT000P1), d'après le code d'avant la conversion :
//   - bons de livraison : accès = aucun Total à « ** » sur PCCONSBL et EXP010 (aucune option fine n'était lue) ;
//   - livraisons à effectuer : accès = aucun Total à « ** » sur PCLIVREFF ;
//   - ordres de préparation (OPR100) : accès = Total, création = AOPT02, modification = AOPT03 (dont livrer un OPR),
//     suppression = AOPT04, édition = AOPT07, chacune refusée aussi quand le Total est à « ** » ; pas de ligne = tout permis ;
//   - pré-BL : le module n'avait aucun programme (ouvert à tous) ; ses écrans appliquent les droits des OPR.
// La portée (représentant imposé, B000F.ILIMIT) se lit sur le droit d'accès : BL, livraisons (dont la liste de préparation),
// OPR (dont les pré-BL, qui lisaient le représentant avec les OPR).
public static class DroitsLogistiqueCatalogue
{
    public const string AccederBl = "bl.acceder";
    public const string AccederLivraisons = "livraisons.acceder";
    public const string AccederOpr = "opr.acceder";
    public const string CreerOpr = "opr.creer";
    public const string ModifierOpr = "opr.modifier";
    public const string SupprimerOpr = "opr.supprimer";
    public const string EditerOpr = "opr.editer";
    public const string AccederPreBl = "prebl.acceder";

    private const string Groupe = "Logistique";
    private const string ProgrammeOpr = "OPR100";

    public static readonly IReadOnlyList<Droit> Bl =
    [
        new(AccederBl, "Bons de livraison : accéder", Groupe, new TraductionAncienne.AucunTotal("PCCONSBL", "EXP010"), SensiblePortee: true),
    ];

    public static readonly IReadOnlyList<Droit> Livraisons =
    [
        new(AccederLivraisons, "Livraisons à effectuer : accéder", Groupe, new TraductionAncienne.AucunTotal("PCLIVREFF"), SensiblePortee: true),
    ];

    public static readonly IReadOnlyList<Droit> Opr =
    [
        new(AccederOpr, "Ordres de préparation : accéder", Groupe, new TraductionAncienne.AucunTotal(ProgrammeOpr), SensiblePortee: true),
        new(CreerOpr, "Ordres de préparation : créer", Groupe, new TraductionAncienne.OptionEtTotal(ProgrammeOpr, 2)),
        new(ModifierOpr, "Ordres de préparation : modifier et livrer (dont transformer un pré-BL en BL)", Groupe, new TraductionAncienne.OptionEtTotal(ProgrammeOpr, 3)),
        new(SupprimerOpr, "Ordres de préparation : supprimer", Groupe, new TraductionAncienne.OptionEtTotal(ProgrammeOpr, 4)),
        new(EditerOpr, "Ordres de préparation : éditer", Groupe, new TraductionAncienne.OptionEtTotal(ProgrammeOpr, 7)),
    ];

    public static readonly IReadOnlyList<Droit> PreBl =
    [
        new(AccederPreBl, "Pré-BL palettes : accéder", Groupe, new TraductionAncienne.ToujoursPermis()),
    ];
}

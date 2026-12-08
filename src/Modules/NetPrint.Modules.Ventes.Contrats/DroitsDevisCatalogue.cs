using NetPrint.Socle.Droits;

namespace NetPrint.Modules.Ventes.Contrats;

// Droits des devis (service unique de droits, IDroits du Noyau).
// Traduction vers l'ancien système (PRT000P1, recette du 27/11) : options du programme DEV100, chacune refusée aussi quand
// le Total de DEV100 est à « ** » : création (nouveau devis, copie, version, hypothèse, renouvellement) = AOPT02,
// modification (saisie d'un devis existant) = AOPT03, détail (fiche du devis) = AOPT05, édition (récapitulatif, offre) =
// AOPT07 ; accès au module = aucun Total à « ** » sur DEV100 et PCCONSDEVI.
// La portée (représentant imposé, B000F.ILIMIT) se lit sur Acceder.
public static class DroitsDevisCatalogue
{
    public const string Acceder = "devis.acceder";
    public const string Creer = "devis.creer";
    public const string Modifier = "devis.modifier";
    public const string Detail = "devis.detail";
    public const string Editer = "devis.editer";

    private const string Groupe = "Devis";
    private const string ProgrammeDroits = "DEV100";

    public static readonly IReadOnlyList<Droit> Tous =
    [
        new(Acceder, "Devis : accéder", Groupe, new TraductionAncienne.AucunTotal(ProgrammeDroits, "PCCONSDEVI"), SensiblePortee: true),
        new(Creer, "Devis : créer", Groupe, new TraductionAncienne.OptionEtTotal(ProgrammeDroits, 2)),
        new(Modifier, "Devis : modifier", Groupe, new TraductionAncienne.OptionEtTotal(ProgrammeDroits, 3)),
        new(Detail, "Devis : voir le détail", Groupe, new TraductionAncienne.OptionEtTotal(ProgrammeDroits, 5)),
        new(Editer, "Devis : éditer (récapitulatif, offre)", Groupe, new TraductionAncienne.OptionEtTotal(ProgrammeDroits, 7)),
    ];
}

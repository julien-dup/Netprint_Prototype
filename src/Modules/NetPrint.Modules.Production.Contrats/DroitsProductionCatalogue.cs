using NetPrint.Socle.Droits;

namespace NetPrint.Modules.Production.Contrats;

// Droits de la production (service unique de droits, IDroits du Noyau).
// Traduction vers l'ancien système (PRT000P1), d'après le code d'avant la conversion (SaisieEnteteDossierDb2.PermisAsync :
// refus si l'option OU le Total est à « ** » ; pas de ligne = permis) :
//   - accès au module = aucun Total à « ** » sur DOSMEN ;
//   - dossiers de fabrication (DOS500C, le programme des commandes) : création = AOPT02 (dossier vierge, depuis un devis,
//     copie, renouvellement, ouverture d'un OF), modification = AOPT03 (en-tête et tous les chapitres), édition = AOPT07 ;
//   - réservations de stock du dossier (STO100) : création = AOPT02, modification = AOPT03, suppression = AOPT04.
// Les Commandes lisent le même programme DOS500C sans le Total (forme Option) : ce sont d'autres droits (commandes.*).
// Le représentant imposé se lit par ITiers.RepresentantImposeAsync (droit « tiers.consulter » du Noyau), pas ici.
public static class DroitsProductionCatalogue
{
    public const string Acceder = "dossiers.acceder";
    public const string Creer = "dossiers.creer";
    public const string Modifier = "dossiers.modifier";
    public const string Editer = "dossiers.editer";
    public const string CreerReservation = "reservations.creer";
    public const string ModifierReservation = "reservations.modifier";
    public const string SupprimerReservation = "reservations.supprimer";

    private const string Groupe = "Production";
    private const string ProgrammeDossiers = "DOS500C";
    private const string ProgrammeReservations = "STO100";

    public static readonly IReadOnlyList<Droit> Tous =
    [
        new(Acceder, "Dossiers de fabrication : accéder", Groupe, new TraductionAncienne.AucunTotal("DOSMEN")),
        new(Creer, "Dossiers de fabrication : créer (dont copier, renouveler, ouvrir un OF)", Groupe, new TraductionAncienne.OptionEtTotal(ProgrammeDossiers, 2)),
        new(Modifier, "Dossiers de fabrication : modifier (en-tête et chapitres)", Groupe, new TraductionAncienne.OptionEtTotal(ProgrammeDossiers, 3)),
        new(Editer, "Dossiers de fabrication : éditer", Groupe, new TraductionAncienne.OptionEtTotal(ProgrammeDossiers, 7)),
        new(CreerReservation, "Réservations de stock d'un dossier : créer", Groupe, new TraductionAncienne.OptionEtTotal(ProgrammeReservations, 2)),
        new(ModifierReservation, "Réservations de stock d'un dossier : modifier", Groupe, new TraductionAncienne.OptionEtTotal(ProgrammeReservations, 3)),
        new(SupprimerReservation, "Réservations de stock d'un dossier : supprimer", Groupe, new TraductionAncienne.OptionEtTotal(ProgrammeReservations, 4)),
    ];
}

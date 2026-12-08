using NetPrint.Socle.Droits;

namespace NetPrint.Modules.Facturation.Contrats;

// Droits de la facturation (service unique de droits, IDroits du Noyau).
// Traduction vers l'ancien système (PRT000P1), d'après le code d'avant la conversion : accès au module = aucun Total à « ** »
// sur PCCONSFACT et FAC080 ; saisie des factures (FAC150) : création = AOPT02, modification = AOPT03, suppression = AOPT04,
// chacune refusée aussi quand le Total est à « ** » ; édition définitive = FAC200 AOPT01, facturation automatique = FAC400
// AOPT01, envoi automatique = PCFACAUTO AOPT01 (ces trois lisent l'option Total, pas l'option Édition) ; comptabilisation
// (FAC210) : préparer, journal et messages inter-sociétés = AOPT01, comptabiliser = AOPT08 (MAJ) avec le Total ; compteurs
// manquants (FAC040) = AOPT02 avec le Total.
// La portée (représentant imposé, B000F.ILIMIT) se lit sur Acceder.
public static class DroitsFacturationCatalogue
{
    public const string Acceder = "facturation.acceder";
    public const string Creer = "factures.creer";
    public const string Modifier = "factures.modifier";
    public const string Supprimer = "factures.supprimer";
    public const string EditerDefinitif = "factures.editer-definitif";
    public const string FacturationAutomatique = "factures.facturation-automatique";
    public const string EnvoiAutomatique = "factures.envoi-automatique";
    public const string PreparerComptabilisation = "comptabilisation.preparer";
    public const string Comptabiliser = "comptabilisation.comptabiliser";
    public const string CreerCompteurs = "factures.creer-compteurs";

    private const string Groupe = "Facturation";

    public static readonly IReadOnlyList<Droit> Tous =
    [
        new(Acceder, "Facturation : accéder", Groupe, new TraductionAncienne.AucunTotal("PCCONSFACT", "FAC080"), SensiblePortee: true),
        new(Creer, "Factures : créer", Groupe, new TraductionAncienne.OptionEtTotal("FAC150", 2)),
        new(Modifier, "Factures : modifier", Groupe, new TraductionAncienne.OptionEtTotal("FAC150", 3)),
        new(Supprimer, "Factures : supprimer", Groupe, new TraductionAncienne.OptionEtTotal("FAC150", 4)),
        new(EditerDefinitif, "Factures : éditer en définitif (dont annuler une édition)", Groupe, new TraductionAncienne.Option("FAC200", 1)),
        new(FacturationAutomatique, "Factures : lancer la facturation automatique", Groupe, new TraductionAncienne.Option("FAC400", 1)),
        new(EnvoiAutomatique, "Factures : lancer l'envoi automatique", Groupe, new TraductionAncienne.Option("PCFACAUTO", 1)),
        new(PreparerComptabilisation, "Comptabilisation : préparer, journal et messages inter-sociétés", Groupe, new TraductionAncienne.Option("FAC210", 1)),
        new(Comptabiliser, "Comptabilisation : comptabiliser", Groupe, new TraductionAncienne.OptionEtTotal("FAC210", 8)),
        new(CreerCompteurs, "Factures : créer les compteurs", Groupe, new TraductionAncienne.OptionEtTotal("FAC040", 2)),
    ];
}

using NetPrint.Socle.Droits;

namespace NetPrint.Modules.Ventes.Contrats;

// Droits des commandes clients et du tableau de bord EDI (service unique de droits, IDroits du Noyau).
// Traduction vers l'ancien système (PRT000P1) : options du programme DOS500C (menu PRTMEN, DOS500S) : création, solde et
// réactivation = AOPT02, modification = AOPT03, suppression = AOPT04, édition = AOPT07 ; forçage de l'encours = une ligne
// DOS901 sans « ** » en Total (sans ligne, personne ne force) ; accès aux modules = aucun Total à « ** » sur leurs programmes.
// La portée (représentant imposé, B000F.ILIMIT) se lit sur Acceder, pour les commandes comme pour l'EDI.
public static class DroitsCommandesCatalogue
{
    public const string Acceder = "commandes.acceder";
    public const string Creer = "commandes.creer";
    public const string Solder = "commandes.solder";   // solder et réactiver une commande
    public const string Modifier = "commandes.modifier";
    public const string Supprimer = "commandes.supprimer";
    public const string Editer = "commandes.editer";
    public const string ForcerEncours = "commandes.forcer-encours";
    public const string AccederEdi = "edi.acceder";

    private const string GroupeCommandes = "Commandes";
    private const string ProgrammeDroits = "DOS500C";

    public static readonly IReadOnlyList<Droit> Commandes =
    [
        new(Acceder, "Commandes : accéder", GroupeCommandes, new TraductionAncienne.AucunTotal("DOS500", "DOSMEN"), SensiblePortee: true),
        new(Creer, "Commandes : créer", GroupeCommandes, new TraductionAncienne.Option(ProgrammeDroits, 2)),
        new(Solder, "Commandes : solder et réactiver", GroupeCommandes, new TraductionAncienne.Option(ProgrammeDroits, 2)),
        new(Modifier, "Commandes : modifier", GroupeCommandes, new TraductionAncienne.Option(ProgrammeDroits, 3)),
        new(Supprimer, "Commandes : supprimer", GroupeCommandes, new TraductionAncienne.Option(ProgrammeDroits, 4)),
        new(Editer, "Commandes : éditer", GroupeCommandes, new TraductionAncienne.Option(ProgrammeDroits, 7)),
        new(ForcerEncours, "Encours : forcer le dépassement", GroupeCommandes, new TraductionAncienne.LigneExigee("DOS901")),
    ];

    public static readonly IReadOnlyList<Droit> Edi =
    [
        new(AccederEdi, "EDI : accéder", "EDI", new TraductionAncienne.AucunTotal("PCTABBORDE")),
    ];
}

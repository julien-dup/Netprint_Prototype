namespace NetPrint.Modules.Atelier.ProduitsFinis.Partage;

// Droits de USERS_TAB (noms renvoyés par PPGlogin au terminal, colonnes AUTO_* : voir AtelierDb2.ColonnesDroits)
public static class DroitsAtelier
{
    public const string DeclarationFab = "auto_declaration_fab";
    public const string EnvoiLog = "auto_envoi_log";
    public const string ReceptionDestockage = "auto_reception_destockage";
    public const string ReceptionLog = "auto_reception_log";
    public const string RangementLog = "auto_rangement_log";
    public const string GroupeRef = "auto_groupe_ref";
    public const string SortiePrepa = "auto_sortie_prepa";
    public const string Expedition = "auto_expedition";
    public const string Destock = "auto_destock";
    public const string Consultation = "auto_consultation";
    public const string Destruction = "auto_destruction";
    public const string TransfertSurplus = "auto_transfert_surplus";
    public const string Inventaire = "auto_inventaire";
}

// Une fonction du menu « Produits finis » (FEN_Menu de ProduitsFinisPPG) : rang et libellé du bouton, droit qui l'affiche,
// adresse de l'écran (vide tant que la fonction n'est pas livrée : bouton grisé « bientôt »), masquée (bouton jamais visible
// dans le WinDev : non affichée tant que son usage n'est pas confirmé).
public sealed record FonctionAtelier(int Rang, string Libelle, string Droit, string Adresse = "", bool Masquee = false)
{
    public bool Livree => Adresse != "";
}

public static class FonctionsAtelier
{
    // Ordre, libellés et droits de FEN_Menu (ZM_Boutons 1 à 19) ; analyse § 3
    public static readonly IReadOnlyList<FonctionAtelier> Toutes =
    [
        new(1, "Déclaration de fabrication", DroitsAtelier.DeclarationFab, AdressesAtelier.DeclarationFabrication),
        new(2, "Envoi", DroitsAtelier.EnvoiLog, AdressesAtelier.EnvoiKimmel),
        new(3, "Réception déstockage", DroitsAtelier.ReceptionDestockage),
        new(4, "Réception", DroitsAtelier.ReceptionLog, AdressesAtelier.ReceptionKimmel),
        new(5, "Stockage", DroitsAtelier.RangementLog, AdressesAtelier.Stockage),
        new(6, "Rangement Kimmel", DroitsAtelier.RangementLog, AdressesAtelier.RangementKimmel),
        new(7, "Fusion palettes", DroitsAtelier.GroupeRef, AdressesAtelier.FusionPalettes),
        new(8, "Reconditionnement/Groupage", DroitsAtelier.GroupeRef, AdressesAtelier.Groupage),
        new(9, "Prépa", DroitsAtelier.SortiePrepa, AdressesAtelier.Prepa),
        new(10, "Picking prépa", DroitsAtelier.SortiePrepa, AdressesAtelier.PickingPrepa),
        new(11, "Chargement expédition", DroitsAtelier.Expedition, AdressesAtelier.Chargement),
        new(12, "Déstockage", DroitsAtelier.Destock, Masquee: true),
        new(13, "Informations unité", DroitsAtelier.Consultation, AdressesAtelier.InformationsUnite),
        new(14, "Consultation d'une référence", DroitsAtelier.Consultation, AdressesAtelier.ConsultationReference),
        new(15, "Consultation d'un emplacement", DroitsAtelier.Consultation, AdressesAtelier.ConsultationEmplacement),
        new(16, "Sortie - Destruction", DroitsAtelier.Destruction, Masquee: true),
        new(17, "Transfert de dépôt", DroitsAtelier.TransfertSurplus, AdressesAtelier.TransfertDepot),
        new(18, "Entrée simple", DroitsAtelier.Destruction, AdressesAtelier.EntreeSimple),
        new(19, "Inventaire", DroitsAtelier.Inventaire, Masquee: true),
    ];

    // Boutons du menu pour un opérateur : ceux de ses droits, sauf les masqués
    public static IEnumerable<FonctionAtelier> Visibles(IReadOnlyCollection<string> droits) =>
        Toutes.Where(f => !f.Masquee && droits.Contains(f.Droit));
}

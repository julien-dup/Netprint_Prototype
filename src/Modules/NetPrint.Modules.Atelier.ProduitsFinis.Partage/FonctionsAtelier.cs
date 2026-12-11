using NetPrint.Modules.Atelier.Partage;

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

public static class FonctionsAtelier
{
    // Ordre, libellés et droits de FEN_Menu (ZM_Boutons 1 à 19) ; analyse § 3
    public static readonly IReadOnlyList<FonctionAtelier> Toutes =
    [
        new(1, "Déclaration de fabrication", DroitsAtelier.DeclarationFab, AdressesProduitsFinis.DeclarationFabrication),
        new(2, "Envoi", DroitsAtelier.EnvoiLog, AdressesProduitsFinis.EnvoiKimmel),
        new(3, "Réception déstockage", DroitsAtelier.ReceptionDestockage),
        new(4, "Réception", DroitsAtelier.ReceptionLog, AdressesProduitsFinis.ReceptionKimmel),
        new(5, "Stockage", DroitsAtelier.RangementLog, AdressesProduitsFinis.Stockage),
        new(6, "Rangement Kimmel", DroitsAtelier.RangementLog, AdressesProduitsFinis.RangementKimmel),
        new(7, "Fusion palettes", DroitsAtelier.GroupeRef, AdressesProduitsFinis.FusionPalettes),
        new(8, "Reconditionnement/Groupage", DroitsAtelier.GroupeRef, AdressesProduitsFinis.Groupage),
        new(9, "Prépa", DroitsAtelier.SortiePrepa, AdressesProduitsFinis.Prepa),
        new(10, "Picking prépa", DroitsAtelier.SortiePrepa, AdressesProduitsFinis.PickingPrepa),
        new(11, "Chargement expédition", DroitsAtelier.Expedition, AdressesProduitsFinis.Chargement),
        new(12, "Déstockage", DroitsAtelier.Destock, Masquee: true),
        new(13, "Informations unité", DroitsAtelier.Consultation, AdressesProduitsFinis.InformationsUnite),
        new(14, "Consultation d'une référence", DroitsAtelier.Consultation, AdressesProduitsFinis.ConsultationReference),
        new(15, "Consultation d'un emplacement", DroitsAtelier.Consultation, AdressesProduitsFinis.ConsultationEmplacement),
        new(16, "Sortie - Destruction", DroitsAtelier.Destruction, Masquee: true),
        new(17, "Transfert de dépôt", DroitsAtelier.TransfertSurplus, AdressesProduitsFinis.TransfertDepot),
        new(18, "Entrée simple", DroitsAtelier.Destruction, AdressesProduitsFinis.EntreeSimple),
        new(19, "Inventaire", DroitsAtelier.Inventaire, Masquee: true),
    ];

    // Boutons du menu pour un opérateur : ceux de ses droits, sauf les masqués
    public static IEnumerable<FonctionAtelier> Visibles(IReadOnlyCollection<string> droits) => VersionsProduitsFinis.Ppg.Visibles(droits);
}

// Versions de la famille Produits finis (docs/atelier/conception-tablettes-sscc.md § 2) : PPG (société 8) et GRAPHIDECOR
// « Produits finis GRAPHIDECOR » (société 29, lot GD1 ; docs/atelier/analyse-graphidecor.md) : même menu, mêmes fonctions et
// mêmes droits ; ce qui les distingue est côté serveur (Versions/GraphiDecor). CFP (société 20, lots CF1 à CF3).
public static class VersionsProduitsFinis
{
    public const string Famille = "PRODUITS_FINIS";

    public static readonly VersionAtelier Ppg = new("PPG", "Produits finis", Famille, AdressesProduitsFinis.Menu, FonctionsAtelier.Toutes);

    public static readonly VersionAtelier GraphiDecor =
        new("GRAPHIDECOR", "Produits finis GRAPHIDECOR", Famille, AdressesProduitsFinis.Menu, FonctionsAtelier.Toutes);

    // CFP (société 20 ; docs/atelier/analyse-cfp.md) : menu de PPG ; son expédition est propre : Prépa (9) = lignes du pré-BL
    // (lot CF2), Picking prépa (10) vers les palettes d'expédition (lot CF3), Chargement (11) au lot CF4, « bientôt » d'ici là
    public static readonly VersionAtelier Cfp = new("CFP", "Produits finis CFP", Famille, AdressesProduitsFinis.Menu,
        [.. FonctionsAtelier.Toutes.Select(f => f.Rang switch
        {
            9 => f with { Adresse = AdressesProduitsFinis.PrepaCfp },
            10 => f with { Adresse = AdressesProduitsFinis.PickingCfp },
            11 => f with { Adresse = "" },
            _ => f,
        })]);

    public static readonly IReadOnlyList<VersionAtelier> Toutes = [Ppg, GraphiDecor, Cfp];

    // Version de la famille d'après le code de la session (menu commun) ; PPG si le code n'en est pas une
    public static VersionAtelier De(string? code) =>
        Toutes.FirstOrDefault(v => string.Equals(v.Code, code, StringComparison.OrdinalIgnoreCase)) ?? Ppg;
}

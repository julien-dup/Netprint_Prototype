using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Rechargement d'un dossier depuis son devis (DOS510 F17, fenêtre DOS51006 « Que voulez-vous recharger ? », revue du 17/11) :
// les chapitres choisis sont remplacés par ceux du devis du dossier (AB001.CCDEV / CCVERS / CCHYP, type de coût CCARC, C par
// défaut). Lot R1 : quantité et prix, taux de gâche, texte technique ; lot R2 : éléments et coloris ; lot R3 : matières et
// sous-traitances ; lot R4 : plan de livraison.
//   - Quantité et prix (SPCHDV) : quantité, prix et prix d'achat (unitaires et au mille), unité, format fini et code de la
//     hauteur ; OF (type 2) : prix et unité à zéro, comme le RPG ; journal NEG100E « M » si la quantité, le prix ou l'unité
//     changent ; alerte « Le format fini a changé : vérifiez l'imposition. » ; « carton par » (AB007.F7CART) repris de
//     l'emballage du devis s'il est renseigné.
//   - Taux de gâche : CCGACT ← DETXGA.
//   - Quantité ou gâche changée : éléments recalculés (tours, mètres, quantité de papier, DOS500 SPRECE).
//   - Texte technique : lignes 1 à 6 du dossier ← lignes du devis (D50002), lignes 7 et 8 gardées ; rien si le texte du devis
//     est vide.
//   - Éléments (R2) : éléments AB003, outils AB003C et plaques AB003B remplacés par ceux du devis (recopie de la création du
//     dossier, n° de ligne = n° d'élément du devis), puis recalculés ; refusé si le papier d'un élément est déjà réservé ou
//     commandé (David, 17/11 : on refuse ; le RPG laissait la réservation ou la commande viser un élément disparu).
//   - Coloris (avec les éléments seulement, comme DOS51006) : AB0031 remplacés par ceux du devis (si DOS005.PDMODC = '1').
//     Éléments sans coloris : les coloris des éléments qui n'existent plus sont retirés (le RPG les laissait).
//   - Matières (R3) : AB002 remplacées par les matières du devis (recopie de la création : regroupées par référence, matière
//     codée reprise si C000F.GREDOS = 'O') ; refusé si une ligne est réservée en stock (F2RES) ou si une commande de matière
//     (A1002, type de stock matière) vise le dossier.
//   - Sous-traitances (R3) : AB006 remplacées par celles du devis ; refusé si une commande de sous-traitance (CSTRD) vise le
//     dossier. Historique DOS040 : MA, ST.
//   - Plan de livraison (R4) : fabrication simple seulement (un OF n'est pas livré, David 14/11), livrée par l'imprimerie
//     (CCECAL = A) ; EXP020 remplacé par les adresses du devis (D50001) : adresse codée (priorité sans adresse en clair) → n°
//     d'adresse client seul, sinon adresse en clair ; observations, transporteur, barème, département, quantité à livrer ;
//     date de livraison du dossier sur chaque ligne (le RPG n'en mettait pas). Refusé si une livraison a déjà eu lieu (quantité
//     livrée sur une ligne, ou BL EXP010 du dossier : le RPG remettait les quantités livrées à zéro), ou si le dossier est en
//     enlèvement client (le RPG vidait alors le plan).
//   - Historique DOS040 (dossier d'avant le jour) : EN (en-tête), TT (texte technique), PA (éléments recalculés).
//   - Devis client (type de coût C) : marqué passé en commande (DETAG = '*'), comme le RPG.
// Écarts au RPG (anomalies) : droit de modification exigé, dossier soldé refusé, une seule transaction ; AB007 n'est plus
// effacé (le RPG perdait les données de fabrication à chaque rechargement) ; éléments recalculés après un changement de
// quantité ou de gâche (le RPG ne le faisait pas) ; les choix ne sont pas perdus après une erreur.
// =====================================================================
public interface IRechargementDevis
{
    // Devis du dossier et droit de recharger ; null si le dossier n'existe pas ou n'est pas accessible
    Task<RechargementPossible?> LireAsync(int numero, string cle, CancellationToken ct = default);

    // RegleMetierException : droit, dossier soldé, devis absent, choix invalide
    Task<ResultatRechargement> RechargerAsync(int numero, string cle, ChoixRechargement choix, CancellationToken ct = default);
}

// Refus : null si le rechargement est possible, sinon la raison (pas de devis, devis introuvable, droit, dossier soldé)
public sealed record RechargementPossible(int Devis, int Version, int Hypothese, string Designation, string? Refus);

public sealed class ChoixRechargement
{
    public bool Tout { get; set; } = true;
    public bool QuantitePrix { get; set; }
    public bool Gache { get; set; }
    public bool TexteTechnique { get; set; }
    public bool Elements { get; set; }
    public bool Coloris { get; set; }
    public bool Matieres { get; set; }
    public bool SousTraitances { get; set; }
    public bool PlanLivraison { get; set; }

    // Chapitres effectivement rechargés (Tout : tous ceux que ces lots savent recharger)
    public ChoixRechargement Effectif() => Tout
        ? new ChoixRechargement
        {
            Tout = false, QuantitePrix = true, Gache = true, TexteTechnique = true, Elements = true, Coloris = true, Matieres = true, SousTraitances = true,
            PlanLivraison = true,
        }
        : new ChoixRechargement
        {
            Tout = false, QuantitePrix = QuantitePrix, Gache = Gache, TexteTechnique = TexteTechnique, Elements = Elements, Coloris = Coloris,
            Matieres = Matieres, SousTraitances = SousTraitances, PlanLivraison = PlanLivraison,
        };

    public bool Detail => QuantitePrix || Gache || TexteTechnique || Elements || Coloris || Matieres || SousTraitances || PlanLivraison;
    public bool Aucun => !Tout && !Detail;
}

// Chapitres rechargés (libellés) et informations à afficher (format fini changé, texte du devis vide…)
public sealed record ResultatRechargement(IReadOnlyList<string> Recharges, IReadOnlyList<string> Informations);

internal sealed class RechargementDevisService(RechargementDevisDb2 donnees, SaisieEnteteDossierDb2 droits, ITiers tiers, IUtilisateurCourant utilisateur)
    : IRechargementDevis
{
    public async Task<RechargementPossible?> LireAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lu = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), await tiers.RepresentantImposeAsync(ct), ct);
        if (lu is null) return null;
        var refus = lu.Refus;
        if (refus is null && !await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct))
            refus = "Vous n'êtes pas autorisé à modifier les dossiers de fabrication.";
        return lu with { Refus = refus };
    }

    public async Task<ResultatRechargement> RechargerAsync(int numero, string cle, ChoixRechargement choix, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.");
        Controler(choix);
        return await donnees.RechargerAsync(u.Societe, u.Profil, numero, UrlsProduction.CleLue(cle), choix,
            await tiers.RepresentantImposeAsync(ct), ct);
    }

    // Contrôles de la fenêtre DOS51006 : « Tout » exclut les autres choix, au moins un choix
    internal static void Controler(ChoixRechargement c)
    {
        if (c.Tout && c.Detail)
            throw new RegleMetierException("« Tout » ne se combine pas avec un autre choix.");
        if (c.Aucun) throw new RegleMetierException("Choisissez ce qu'il faut recharger.");
        if (c.Coloris && !c.Elements) throw new RegleMetierException("Les coloris se rechargent avec les éléments.");
    }

    // Journal NEG100E : quantité, prix ou unité changés
    internal static bool JournalNecessaire(EtatQuantitePrix avant, EtatQuantitePrix apres) =>
        avant.Quantite != apres.Quantite || avant.Prix != apres.Prix || avant.PrixAchat != apres.PrixAchat || avant.Unite != apres.Unite;

    // Nouvelle quantité et nouveaux prix d'après le devis ; OF (type 2) : prix et unité à zéro (RPG)
    internal static EtatQuantitePrix DepuisDevis(DevisRecharge d, bool of) => of
        ? new EtatQuantitePrix(d.Quantite, 0, 0, 0, 0, "")
        : new EtatQuantitePrix(d.Quantite, d.Prix, d.PrixAchat, d.PrixMille, d.PrixAchatMille, d.Unite);
}

internal sealed record EtatQuantitePrix(long Quantite, decimal Prix, decimal PrixAchat, decimal PrixMille, decimal PrixAchatMille, string Unite);

internal sealed record DevisRecharge(long Quantite, decimal Prix, decimal PrixAchat, decimal PrixMille, decimal PrixAchatMille, string Unite,
    decimal Gache, decimal Largeur, decimal Hauteur, decimal Troisieme, string CodeHauteur, decimal Emballage);

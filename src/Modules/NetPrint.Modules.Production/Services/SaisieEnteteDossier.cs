using System.Globalization;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Modification de l'en-tête d'un dossier de fabrication (lot P2a) : reprise de DOS500 option 02 (écrans DOS50002 et DOS50003,
// appelé par DOS510). Client, date, enseigne, catégorie, type et modèle ne changent pas (zones protégées sans F17).
// Écriture en une transaction (le RPG n'en avait pas) : AB001, journal NEG100E (ligne 0) si la quantité, le prix, l'unité,
// le représentant ou le type changent (R36), devis lié marqué / démarqué (R42), date de fin de fabrication des articles
// (AB0020) qui avaient l'ancienne date de livraison (R47), historique DOS040 d'un dossier antérieur au jour (R38), marqueurs
// Direct Planning DIR100 (R39) et agenda EVE100 d'une commande simple (R48) réécrits sans appel IBM i (MarqueursAgendaDb2) ;
// audit EVE200 après la validation (R49).
// À venir : export Direct Planning à la modification de la date (R40, DIRCAL + CSV, avec le lot de la gamme), facturation
// automatique AB001FA d'une commande simple (F13). Non repris : commission par méthode B/D/E/F (R22 : toutes les sociétés
// de NP11F sont en méthode A), encours DOS901 (R24, sans objet en modification), sens d'enroulement.
// =====================================================================
public interface ISaisieEnteteDossier
{
    Task<ContexteSaisieDossier> LireContexteAsync(CancellationToken ct = default);

    // null si le dossier n'existe pas, n'est pas de type 1 ou 2 ou n'est pas accessible
    Task<EnteteDossierSaisie?> LireAsync(int numero, string cle, CancellationToken ct = default);

    // SaisieDossierInvalideException : zones à corriger ; RegleMetierException : dossier soldé, droits, modification concurrente.
    // Renvoie les informations à montrer après l'enregistrement (articles dont la date de fin de fabrication est gardée).
    Task<IReadOnlyList<string>> ModifierAsync(EnteteDossierSaisie saisie, CancellationToken ct = default);
}

public sealed record CodeLibelleDossier(string Code, string Libelle);

// Type de produit du dossier (AA0002 de sa catégorie, sinon celui sans catégorie), comme DOS500 SPPROD : libellés variables
// (TPLBFF, TPLBNC, TPLBNL) et zones affichées (TPOPT1 : 1er car. format ouvert, 3e car. 3e côté ; ONNCAR, ONNLC)
public sealed record TypeProduitDossier(string LibelleFormatFini, string LibelleElements, string LibelleLiasses, bool AfficheFormatOuvert,
    bool Affiche3emeCote, bool AfficheElementsSupplementaires, bool AfficheLiasses)
{
    public static readonly TypeProduitDossier ParDefaut =
        new("Format fini", "Nombre d'éléments", "Nombre de liasses", true, true, true, true);
}

public sealed record ContexteSaisieDossier(
    bool Modifier,                                         // PRT000P1 DOS500C AOPT03
    bool ToleranceObligatoire,                             // DOS005.PCTRTOL
    bool SousTraitanceSaisissable,                         // DOS005.PSTRIS
    IReadOnlyList<CodeLibelleDossier> ModesReglement,      // AA00081 RG
    IReadOnlyList<CodeLibelleDossier> CodesVente,          // FAC020 type V
    IReadOnlyList<CodeLibelleDossier> Unites,              // AA00083 UV
    IReadOnlyList<CodeLibelleDossier> TypesProduction);    // AA00081 TP

// En-tête lu puis modifié à l'écran. Les zones « Identité » ne sont pas modifiables.
public sealed class EnteteDossierSaisie
{
    // Identité (lecture seule)
    public int Numero { get; set; }
    public string Cle { get; set; } = "";
    public TypeDossier Type { get; set; }
    public int CompteGeneral { get; set; }
    public int CompteClient { get; set; }
    public string NomClient { get; set; } = "";
    public string Enseigne { get; set; } = "";
    public string Categorie { get; set; } = "";
    public string SousCategorie { get; set; } = "";
    public DateOnly? DateDossier { get; set; }
    public int Modele { get; set; }
    public bool Solde { get; set; }
    public bool InterlocuteurObligatoire { get; set; }     // client CDOPT6 = 'O' (type 1)
    public bool PoidsObligatoire { get; set; }             // client CDOPT5 = 'O' (type 1)
    public decimal PrixCession { get; set; }               // CCPXCE, repris dans le journal NEG100E

    // Dossier
    public string Designation1 { get; set; } = "";
    public string Designation2 { get; set; } = "";
    public long? Quantite { get; set; }
    public long? QuantiteTolerance { get; set; }
    public decimal? PourcentageTolerance { get; set; }
    public string ReferenceImprime { get; set; } = "";
    public int? Devis { get; set; }
    public int? VersionDevis { get; set; }
    public int? HypotheseDevis { get; set; }
    public bool ForcerDevisCommande { get; set; }          // F19 : lier un devis déjà passé en commande
    public int? DossierPrecedent { get; set; }
    public string CleDossierPrecedent { get; set; } = "";
    public int? DossierMere { get; set; }
    public string CleDossierMere { get; set; } = "";

    // Livraison
    public DateOnly? DateLivraison { get; set; }
    public int? SemaineLivraison { get; set; }
    public int? AnneeLivraison { get; set; }
    public string Heure { get; set; } = "";                // « hh:mm » ou vide
    public string EnlevementOuLivraison { get; set; } = "A";   // E enlèvement, A à livrer
    public string Port { get; set; } = "";                 // D, A, F
    public int? NbLieux { get; set; }
    public string AdresseLivraison { get; set; } = "";     // CCLFAC : F, L, R, C
    public int? NbFractions { get; set; }
    public int? EspacementMois { get; set; }
    public DateOnly? DateMiseADisposition { get; set; }   // CCDMADC : date souhaitée par le client (la date de mise à disposition
                                                          // d'un OF est DateLivraison, CCDTLA/M/J, comme la livraison d'une commande simple)
    public DateOnly? DateConfirmee { get; set; }          // CCDCONF : date confirmée initiale (vide : celle de livraison, DOS500)

    // Client et commercial
    public string ReferenceCommande { get; set; } = "";
    public DateOnly? DateCommandeClient { get; set; }
    public string Interlocuteur { get; set; } = "";
    public int? CompteGeneralFacture { get; set; }
    public int? CompteClientFacture { get; set; }
    public int? Representant { get; set; }
    public decimal? TauxCommission { get; set; }
    public decimal? Prix { get; set; }
    public string Unite { get; set; } = "";
    public string CodeVente { get; set; } = "";
    public bool Revendeur { get; set; }
    public int? AdresseArc { get; set; }

    // Fabrication
    public string Fabricant { get; set; } = "";
    public string TypeProduction { get; set; } = "";
    public string MachinePrincipale { get; set; } = "";
    public string MachineSecondaire { get; set; } = "";
    public bool Bat { get; set; }
    public bool BatMachine { get; set; }                   // CCOPT9 (« BAT Machine » de DOS50002)
    public string TypeBat { get; set; } = "";              // C client, I interne
    public DateOnly? DateBat { get; set; }
    public bool Maquette { get; set; }
    public DateOnly? DateMaquette { get; set; }
    public string Norme { get; set; } = "";
    public decimal? LargeurFini { get; set; }
    public decimal? HauteurFini { get; set; }
    public decimal? TroisiemeCote { get; set; }
    public decimal? LargeurOuvert { get; set; }
    public decimal? HauteurOuvert { get; set; }
    // Revue du 16/11 : nombre d'éléments (CCNCAH, + CCNCAR), liasses (CCNEXL) ; libellés et zones affichées selon le type de
    // produit (AA0002, comme DOS500 SPPROD)
    public int? NbElements { get; set; }
    public int? NbElementsSupplementaires { get; set; }
    public int? NbLiasses { get; set; }
    public TypeProduitDossier TypeProduit { get; set; } = TypeProduitDossier.ParDefaut;
    public string ExemplaireOuPli { get; set; } = "";      // E, P ; vide ou « 0 » (anciens dossiers) : ni l'un ni l'autre
    public int? NombreExemplaires { get; set; }
    public long? EmballagePar { get; set; }
    public decimal? Poids { get; set; }

    // Conditions
    public string ModeReglement { get; set; } = "";
    public int? Echeance { get; set; }
    public int? Le { get; set; }
    public int? Arrete { get; set; }
    public string Releve { get; set; } = "";
    public string TypeFacturation { get; set; } = "1";     // 1 totale, 2 par livraison
    public bool AvecDevis { get; set; }
    public bool EditionDossier { get; set; }
    public bool EditionEtiquettes { get; set; }
    public bool SousTraitee { get; set; }
    public bool UneReferenceParMontage { get; set; }      // CCOP13 (DOS50003 « 1 réf/montage »)
    public string CodeStat1 { get; set; } = "";
    public string CodeStat2 { get; set; } = "";
    public string CodeStat3 { get; set; } = "";

    // Empreinte de l'en-tête lu (modification concurrente)
    public string Empreinte { get; set; } = "";

    public EnteteDossierSaisie Copier() => (EnteteDossierSaisie)MemberwiseClone();
}

public sealed record ErreurSaisieDossier(string Zone, string Message);

public sealed class SaisieDossierInvalideException(IReadOnlyList<ErreurSaisieDossier> erreurs)
    : Exception(string.Join(" ", erreurs.Select(e => e.Message)))
{
    public IReadOnlyList<ErreurSaisieDossier> Erreurs { get; } = erreurs;
}

// Résultat des contrôles d'existence (une lecture par zone renseignée)
internal sealed record ReferencesDossier(
    bool ClientFactureExiste, bool RepresentantExiste, bool FabricantExiste, bool TypeProductionExiste,
    bool MachinePrincipaleExiste, bool MachineSecondaireExiste, bool NormeExiste, string? TypeCodeVente, bool UniteExiste,
    bool ModeReglementExiste, bool AdresseArcExiste, bool DevisExiste, bool DevisDejaCommande, bool DossierPrecedentExiste,
    bool DossierMereValide, bool SemaineExiste, (int Annee, int Semaine)? SemaineDeLaDate, bool[] CodesStatExistent);

internal sealed class SaisieEnteteDossierService(SaisieEnteteDossierDb2 donnees, ITiers tiers, IUtilisateurCourant utilisateur)
    : ISaisieEnteteDossier
{
    // Droits de la gestion des dossiers (menu PRTMEN → DOS500C), comme les commandes
    public const string ProgrammeDroits = "DOS500C";

    public async Task<ContexteSaisieDossier> LireContexteAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await donnees.ContexteAsync(u.Societe, u.Profil, ProgrammeDroits, ct);
    }

    public async Task<EnteteDossierSaisie?> LireAsync(int numero, string cle, CancellationToken ct = default)
    {
        if (numero <= 0) return null;
        var u = await utilisateur.ExigerAsync();
        var e = await donnees.LireAsync(u.Societe, numero, CleLue(cle), await tiers.RepresentantImposeAsync(ct), ct);
        if (e is null) return null;
        e.Empreinte = Empreinte(e);
        e.TypeProduit = await donnees.TypeProduitAsync(u.Societe, e.Categorie, ct) ?? TypeProduitDossier.ParDefaut;
        return e;
    }

    public async Task<IReadOnlyList<string>> ModifierAsync(EnteteDossierSaisie saisie, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var (modifier, toleranceObligatoire) = await donnees.ParametresModificationAsync(u.Societe, u.Profil, ProgrammeDroits, ct);
        if (!modifier) throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.");
        var impose = await tiers.RepresentantImposeAsync(ct);
        var avant = await donnees.LireAsync(u.Societe, saisie.Numero, CleLue(saisie.Cle), impose, ct)
            ?? throw new RegleMetierException("Ce dossier n'existe plus ou ne vous est pas accessible.");
        if (avant.Solde) throw new RegleMetierException("Le dossier est soldé : son en-tête ne peut plus être modifié.");

        var s = Normaliser(saisie);
        // Zones d'identité reprises du dossier lu : l'écran ne les modifie pas
        (s.Type, s.CompteGeneral, s.CompteClient, s.Enseigne, s.Categorie, s.SousCategorie, s.DateDossier, s.Modele) =
            (avant.Type, avant.CompteGeneral, avant.CompteClient, avant.Enseigne, avant.Categorie, avant.SousCategorie, avant.DateDossier, avant.Modele);
        (s.InterlocuteurObligatoire, s.PoidsObligatoire) = (avant.InterlocuteurObligatoire, avant.PoidsObligatoire);
        if (impose is { } rep) s.Representant = rep;   // un représentant imposé ne change pas le représentant du dossier

        var r = await donnees.VerifierAsync(u.Societe, s, avant, ct);
        var erreurs = Controler(s, r, toleranceObligatoire);
        if (erreurs.Count > 0) throw new SaisieDossierInvalideException(erreurs);
        // Avec une date, la semaine est celle de la date (DOS500) ; date hors du calendrier D300F : pas de semaine
        if (s.DateLivraison is not null)
            (s.AnneeLivraison, s.SemaineLivraison) = r.SemaineDeLaDate is { } sem ? ((int?)sem.Annee, (int?)sem.Semaine) : (null, null);

        var resultat = await donnees.ModifierAsync(u.Societe, u.Profil, s, avant, Empreinte, ct)
            ?? throw new RegleMetierException("L'en-tête a été modifié par un autre utilisateur depuis son ouverture : rechargez le dossier.");
        return resultat;
    }

    private static string CleLue(string? cle) => Contrats.UrlsProduction.CleLue(cle);

    // Zones comparées pour détecter une modification concurrente
    internal static string Empreinte(EnteteDossierSaisie e) => string.Join("|",
        e.Designation1, e.Designation2, e.Quantite, e.QuantiteTolerance, e.PourcentageTolerance, e.ReferenceImprime, e.Devis,
        e.VersionDevis, e.HypotheseDevis, e.DossierPrecedent, e.CleDossierPrecedent, e.DossierMere, e.CleDossierMere,
        e.DateLivraison, e.SemaineLivraison, e.AnneeLivraison, e.Heure, e.EnlevementOuLivraison, e.Port, e.NbLieux, e.AdresseLivraison,
        e.NbFractions, e.EspacementMois, e.ReferenceCommande, e.DateCommandeClient, e.Interlocuteur, e.CompteGeneralFacture,
        e.CompteClientFacture, e.Representant, e.TauxCommission, e.Prix, e.Unite, e.CodeVente, e.Revendeur, e.AdresseArc,
        e.Fabricant, e.TypeProduction, e.MachinePrincipale, e.MachineSecondaire, e.Bat, e.TypeBat, e.DateBat, e.Maquette,
        e.DateMaquette, e.BatMachine, e.Norme, e.LargeurFini, e.HauteurFini, e.TroisiemeCote, e.LargeurOuvert, e.HauteurOuvert, e.ExemplaireOuPli,
        e.NombreExemplaires, e.EmballagePar, e.Poids, e.ModeReglement, e.Echeance, e.Le, e.Arrete, e.Releve, e.TypeFacturation,
        e.AvecDevis, e.EditionDossier, e.EditionEtiquettes, e.SousTraitee, e.CodeStat1, e.CodeStat2, e.CodeStat3, e.Solde,
        e.DateMiseADisposition, e.DateConfirmee, e.UneReferenceParMontage, e.NbElements, e.NbElementsSupplementaires, e.NbLiasses);

    // Codes en majuscules, textes sans blancs autour, coupés à la longueur des zones AB001
    internal static EnteteDossierSaisie Normaliser(EnteteDossierSaisie saisie)
    {
        var s = saisie.Copier();
        static string Code(string? v, int n) => Coupe((v ?? "").Trim().ToUpperInvariant(), n);
        static string Texte(string? v, int n) => Coupe((v ?? "").Trim(), n);
        static string Coupe(string v, int n) => v.Length > n ? v[..n] : v;
        s.Designation1 = Texte(s.Designation1, 40);
        s.Designation2 = Texte(s.Designation2, 40);
        s.ReferenceImprime = Texte(s.ReferenceImprime, 15);
        s.CleDossierPrecedent = Code(s.CleDossierPrecedent, 1);
        s.CleDossierMere = Code(s.CleDossierMere, 1);
        s.Heure = (s.Heure ?? "").Trim();
        s.EnlevementOuLivraison = Code(s.EnlevementOuLivraison, 1);
        s.Port = Code(s.Port, 1);
        s.AdresseLivraison = Code(s.AdresseLivraison, 1);
        s.ReferenceCommande = Texte(s.ReferenceCommande, 15);
        s.Interlocuteur = Texte(s.Interlocuteur, 39);
        s.Unite = Code(s.Unite, 2);
        s.CodeVente = Code(s.CodeVente, 1);
        s.Fabricant = Code(s.Fabricant, 3);
        s.TypeProduction = Code(s.TypeProduction, 1);
        s.MachinePrincipale = Code(s.MachinePrincipale, 3);
        s.MachineSecondaire = Code(s.MachineSecondaire, 3);
        s.TypeBat = Code(s.TypeBat, 1);
        s.Norme = Code(s.Norme, 4);
        s.ExemplaireOuPli = Code(s.ExemplaireOuPli, 1);
        s.ModeReglement = Code(s.ModeReglement, 2);
        s.Releve = Code(s.Releve, 1);
        s.TypeFacturation = Code(s.TypeFacturation, 1);
        s.CodeStat1 = Code(s.CodeStat1, 3);
        s.CodeStat2 = Code(s.CodeStat2, 3);
        s.CodeStat3 = Code(s.CodeStat3, 3);
        // Enlèvement : ni port, ni lieux, ni adresse, ni fractionnement (R26)
        if (s.EnlevementOuLivraison == "E")
            (s.Port, s.NbLieux, s.AdresseLivraison, s.NbFractions, s.EspacementMois) = ("", null, "", null, null);
        // Sans BAT ni maquette : pas de type ni de date (R21)
        if (!s.Bat) (s.TypeBat, s.DateBat) = ("", null);
        if (!s.Maquette) s.DateMaquette = null;
        // Date confirmée initiale : celle de livraison tant qu'elle n'est pas donnée (DOS500 SPVAL)
        s.DateConfirmee ??= s.DateLivraison;
        if (s.ExemplaireOuPli == "") s.NombreExemplaires = null;
        return s;
    }

    // Échéances admises (TJE de DOS500) et relevés (TTR)
    private static readonly int[] Echeances = [0, 20, 30, 45, 60, 90, 120, 150, 180];
    private const string Releves = "RNHDQM";

    // Contrôles des écrans DOS50002 / DOS50003 (R21, R25, R26, R28) ; messages en clair (PRTMSG absent des sources)
    internal static List<ErreurSaisieDossier> Controler(EnteteDossierSaisie s, ReferencesDossier r, bool toleranceObligatoire)
    {
        var e = new List<ErreurSaisieDossier>();
        void Erreur(string zone, string message) => e.Add(new(zone, message));

        if (s.Designation1 == "") Erreur(nameof(s.Designation1), "La désignation est obligatoire.");
        if (s.Quantite is < 0) Erreur(nameof(s.Quantite), "La quantité ne peut pas être négative.");

        // Livraison : date ou semaine (DOS0014), semaine existante, après la commande du client (DAT0022)
        // Même zone (CCDTLA/M/J) : date de livraison d'une fabrication simple, de mise à disposition d'un OF (David, 14/11)
        var quoi = s.Type == TypeDossier.Of ? "mise à disposition" : "livraison";
        if (s.DateLivraison is null && s.SemaineLivraison is not > 0)
            Erreur(nameof(s.DateLivraison), $"Indiquez la date ou la semaine de {quoi}.");
        if (s.DateLivraison is null && s.SemaineLivraison is > 0 && s.AnneeLivraison is not > 0)
            Erreur(nameof(s.SemaineLivraison), "Indiquez l'année de la semaine de livraison.");
        else if (s.DateLivraison is null && s.SemaineLivraison is > 0 && (s.SemaineLivraison > 53 || !r.SemaineExiste))
            Erreur(nameof(s.SemaineLivraison), "Cette semaine n'existe pas dans le calendrier.");
        if (s.DateLivraison is { } dl && s.DateCommandeClient is { } dc && dl < dc)
            Erreur(nameof(s.DateLivraison), $"La date de {quoi} est antérieure à la date de commande du client.");
        if (s.DateMiseADisposition is { } ds && s.DateCommandeClient is { } dc2 && ds < dc2)
            Erreur(nameof(s.DateMiseADisposition), "La date souhaitée est antérieure à la date de commande du client.");
        if (s.DateConfirmee is { } dcf && s.DateCommandeClient is { } dc3 && dcf < dc3)
            Erreur(nameof(s.DateConfirmee), "La date confirmée est antérieure à la date de commande du client.");
        if (s.Heure != "" && !HeureValide(s.Heure)) Erreur(nameof(s.Heure), "Heure invalide (hh:mm, 24:59 au plus).");

        if (s.Interlocuteur == "" && s.InterlocuteurObligatoire && s.Type == TypeDossier.CommandeSimple)
            Erreur(nameof(s.Interlocuteur), "Ce client exige un interlocuteur.");
        if (s.Poids is not > 0 && s.PoidsObligatoire && s.Type == TypeDossier.CommandeSimple)
            Erreur(nameof(s.Poids), "Ce client exige le poids unitaire.");

        // Références
        // Client facturé, code vente, adresse d'envoi de l'ARC : commande simple seulement (un OF ne se facture pas, revue du 16/11)
        if (s.Type != TypeDossier.Of && s.CompteClientFacture is > 0 && !r.ClientFactureExiste) Erreur(nameof(s.CompteClientFacture), "Client facturé inconnu.");
        if (s.Representant is > 0 && !r.RepresentantExiste) Erreur(nameof(s.Representant), "Représentant inconnu.");
        if (s.Fabricant != "" && !r.FabricantExiste) Erreur(nameof(s.Fabricant), "Fabricant inconnu.");
        if (s.TypeProduction != "" && !r.TypeProductionExiste) Erreur(nameof(s.TypeProduction), "Type de production inconnu.");
        if (s.MachinePrincipale != "" && !r.MachinePrincipaleExiste) Erreur(nameof(s.MachinePrincipale), "Machine inconnue.");
        if (s.MachineSecondaire != "" && !r.MachineSecondaireExiste) Erreur(nameof(s.MachineSecondaire), "Machine inconnue.");
        if (s.Norme != "" && !r.NormeExiste) Erreur(nameof(s.Norme), "Norme inconnue.");
        if (s.Type != TypeDossier.Of && s.CodeVente != "" && r.TypeCodeVente != "V") Erreur(nameof(s.CodeVente), r.TypeCodeVente is null ? "Code ligne inconnu." : "Ce code ligne n'est pas un code de vente.");
        if (s.Unite != "" && !r.UniteExiste) Erreur(nameof(s.Unite), "Unité de vente inconnue.");
        if (s.Type != TypeDossier.Of && s.AdresseArc is > 0 && !r.AdresseArcExiste) Erreur(nameof(s.AdresseArc), "Cette adresse n'existe pas pour le client.");
        if (s.Devis is > 0 && !r.DevisExiste) Erreur(nameof(s.Devis), "Devis inconnu (n°, version, hypothèse).");
        if (s.Devis is > 0 && r.DevisExiste && r.DevisDejaCommande && !s.ForcerDevisCommande)
            Erreur(nameof(s.ForcerDevisCommande), "Ce devis est déjà passé en commande : cochez « Lier quand même » pour le confirmer.");
        if (s.DossierPrecedent is > 0 && !r.DossierPrecedentExiste) Erreur(nameof(s.DossierPrecedent), "Dossier précédent inconnu.");
        if (s.DossierMere is > 0 && !r.DossierMereValide) Erreur(nameof(s.DossierMere), "Le dossier mère doit exister et être un OF ou une commande simple.");
        string[] stats = [s.CodeStat1, s.CodeStat2, s.CodeStat3];
        for (var i = 0; i < 3; i++)
            if (stats[i] != "" && !r.CodesStatExistent[i]) Erreur($"CodeStat{i + 1}", $"Code statistique {i + 1} inconnu.");

        // BAT et maquette
        if (s.Bat)
        {
            if (s.TypeBat is not ("C" or "I")) Erreur(nameof(s.TypeBat), "Type de BAT : C (client) ou I (interne).");
            if (s.DateBat is { } db && s.DateLivraison is { } l1 && db > l1) Erreur(nameof(s.DateBat), "Le BAT est prévu après la livraison.");
            if (s.DateBat is { } db2 && s.DateCommandeClient is { } c1 && db2 < c1) Erreur(nameof(s.DateBat), "Le BAT est prévu avant la commande du client.");
        }
        if (s.Maquette && s.DateMaquette is null) Erreur(nameof(s.DateMaquette), "Indiquez la date de la maquette.");

        // Tolérance (R21, SPCTOL : % et quantité cohérents à ± 0,5 % et ± 1 exemplaire)
        if (toleranceObligatoire && s.QuantiteTolerance is not > 0 && s.PourcentageTolerance is not > 0)
            Erreur(nameof(s.PourcentageTolerance), "La tolérance est obligatoire.");
        if (s.QuantiteTolerance is > 0 && s.PourcentageTolerance is > 0 && s.Quantite is > 0 && !ToleranceCoherente(s.Quantite.Value,
                s.QuantiteTolerance.Value, s.PourcentageTolerance.Value))
            Erreur(nameof(s.QuantiteTolerance), "La quantité de tolérance ne correspond pas au pourcentage.");

        // Formats : deux cotes ensemble, ouvert au moins égal au fini (FMT0002)
        if ((s.LargeurFini is > 0) != (s.HauteurFini is > 0)) Erreur(nameof(s.LargeurFini), "Saisissez la largeur et la hauteur du format fini.");
        if ((s.LargeurOuvert is > 0) != (s.HauteurOuvert is > 0)) Erreur(nameof(s.LargeurOuvert), "Saisissez la largeur et la hauteur du format ouvert.");
        if (s.LargeurOuvert is > 0 && s.LargeurFini is > 0 && s.HauteurOuvert is > 0 && s.HauteurFini is > 0
            && (s.LargeurOuvert < s.LargeurFini || s.HauteurOuvert < s.HauteurFini))
            Erreur(nameof(s.LargeurOuvert), "Le format ouvert ne peut pas être plus petit que le format fini.");
        if (s.ExemplaireOuPli is not ("" or "0" or "E" or "P")) Erreur(nameof(s.ExemplaireOuPli), "E (exemplaires) ou P (plis).");
        else if (s.ExemplaireOuPli is "E" or "P" && s.NombreExemplaires is not > 0) Erreur(nameof(s.NombreExemplaires), "Indiquez le nombre.");

        if (s.NbElements is < 0 or > 99) Erreur(nameof(s.NbElements), "Entre 0 et 99.");
        if (s.NbElementsSupplementaires is < 0 or > 99) Erreur(nameof(s.NbElements), "Entre 0 et 99.");
        if (s.NbLiasses is < 0 or > 999) Erreur(nameof(s.NbLiasses), "Entre 0 et 999.");

        // Conditions (R25), fabrication simple seulement : un OF ne se facture pas, ses conditions de règlement et son type de
        // facturation ne sont ni affichés ni contrôlés (gardés tels quels, David 16/11)
        if (s.Type != TypeDossier.Of)
        {
            if (s.ModeReglement != "" && !r.ModeReglementExiste) Erreur(nameof(s.ModeReglement), "Mode de règlement inconnu.");
            if (s.Echeance is { } ech && !Echeances.Contains(ech)) Erreur(nameof(s.Echeance), "Échéance : 0, 20, 30, 45, 60, 90, 120, 150 ou 180 jours.");
            if (s.Echeance is > 0 && s.ModeReglement == "") Erreur(nameof(s.ModeReglement), "Une échéance demande un mode de règlement.");
            if (s.Le is < 0 or > 31) Erreur(nameof(s.Le), "Jour entre 0 et 31.");
            if (s.Arrete is < 0 or > 31) Erreur(nameof(s.Arrete), "Jour entre 0 et 31.");
            if (s.Releve != "" && !Releves.Contains(s.Releve, StringComparison.Ordinal)) Erreur(nameof(s.Releve), "Relevé : R, N, H, D, Q ou M.");
            if (s.TypeFacturation is not ("" or "1" or "2")) Erreur(nameof(s.TypeFacturation), "Facturation totale (1) ou par livraison (2).");
        }

        // Livraison (R26), fabrication simple seulement : pas de livraison pour un OF (production stockée, David 14/11), ses zones
        // de livraison ne sont ni affichées ni contrôlées (gardées telles quelles)
        // Vide : ancien dossier sans mode de livraison, accepté tel quel (les contrôles « à livrer » ne s'appliquent pas)
        if (s.Type != TypeDossier.Of)
        {
            if (s.EnlevementOuLivraison is not ("" or "E" or "A")) Erreur(nameof(s.EnlevementOuLivraison), "Enlèvement (E) ou à livrer (A).");
            if (s.EnlevementOuLivraison == "A")
            {
                if (s.Port is not ("D" or "A" or "F")) Erreur(nameof(s.Port), "Port : D, A ou F.");
                if (s.NbLieux is not > 0) Erreur(nameof(s.NbLieux), "Indiquez le nombre de lieux de livraison.");
                if (s.AdresseLivraison is not ("F" or "L" or "R" or "C")) Erreur(nameof(s.AdresseLivraison), "Adresse : F, L, R ou C.");
                if (s.NbFractions is > 1 && s.EspacementMois is not > 0) Erreur(nameof(s.EspacementMois), "Livré en plusieurs fois : indiquez l'espacement en mois.");
                if (s.NbFractions is not > 1 && s.EspacementMois is > 0) Erreur(nameof(s.EspacementMois), "Une seule livraison : pas d'espacement.");
            }
        }
        return e;
    }

    internal static bool HeureValide(string heure)
    {
        var parties = heure.Split(':');
        return parties.Length == 2 && int.TryParse(parties[0], NumberStyles.None, CultureInfo.InvariantCulture, out var h)
            && int.TryParse(parties[1], NumberStyles.None, CultureInfo.InvariantCulture, out var m) && h <= 24 && m <= 59;
    }

    // CCHRLV (NUMERIC 4,2) : heure « hh,mm » (14:30 → 14,30)
    internal static decimal HeureNumerique(string heure) =>
        HeureValide(heure) ? int.Parse(heure.Split(':')[0], CultureInfo.InvariantCulture) + int.Parse(heure.Split(':')[1], CultureInfo.InvariantCulture) / 100m : 0m;

    internal static string HeureTexte(decimal hhmm)
    {
        if (hhmm <= 0) return "";
        var h = (int)Math.Truncate(hhmm);
        return $"{h:00}:{(int)Math.Round((hhmm - h) * 100):00}";
    }

    // SPCTOL : la quantité de tolérance attendue (quantité × % / 100) à ± 0,5 % de la quantité et ± 1 exemplaire près
    internal static bool ToleranceCoherente(long quantite, long tolerance, decimal pourcentage)
    {
        var attendue = quantite * pourcentage / 100m;
        return Math.Abs(tolerance - attendue) <= quantite * 0.005m + 1;
    }
}

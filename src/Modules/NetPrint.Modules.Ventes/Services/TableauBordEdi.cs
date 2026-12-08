using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Noyau.Droits;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Tableau de bord EDI (reprise du projet WinDev TableauBordEDI, fiche docs/ventes/fiches/TableauBordEDI.md) : lignes de
// commandes reçues par EDI (EDI100, une ligne par poste de message ORDERS / ORDCHG), avec les lignes NetPrint qui leur sont
// rattachées (EDI105 → NEG100). Une ligne avec un n° de contrat est un appel sur une ligne « à la demande » ; sans contrat,
// une commande ferme. Lot 1 : lecture seule (liste et fiche d'une ligne EDI) ; les traitements viennent ensuite.
// Écarts volontaires avec FEN_TableauBordEDI :
//   - lignes non attribuées (EDINIT vide) ajoutées à celles de l'assistante avec les mêmes critères ; le WinDev les ajoutait
//     toutes, sans aucun filtre de statut, de date ni de client (anomalie B5 de la fiche) ;
//   - critères par défaut mémorisés par utilisateur (préférences de la grille) et non par poste (TableauBordEDI.ini) ;
//   - représentant imposé : seulement les lignes de ses clients (le WinDev ne filtrait pas) ;
//   - versions d'une même commande / poste regroupées par client NetPrint (identifiant EDI si le client n'est pas trouvé) :
//     le WinDev regroupait par identifiant EDI, alors qu'un même client en envoie deux (Dior) ;
//   - « confirmée au … » sans date de début : les lignes jamais confirmées (EDDATC = 0001-01-01) n'en font plus partie.
// =====================================================================
public interface ITableauBordEdi
{
    // RegleMetierException : critères incohérents (période inversée, compte client sans compte général)
    Task<ResultatTableauBordEdi> RechercherAsync(CriteresEdi criteres, CancellationToken ct = default);

    // null si la ligne n'existe pas ou n'est pas accessible
    Task<FicheLigneEdi?> LireAsync(long id, CancellationToken ct = default);
}

public sealed class CriteresEdi
{
    public int? CompteGeneral { get; set; }
    public int? CompteClient { get; set; }
    public string Assistante { get; set; } = "";
    public string Commande { get; set; } = "";
    public string Poste { get; set; } = "";
    public DateOnly? ReceptionDu { get; set; }
    public DateOnly? ReceptionAu { get; set; }
    public DateOnly? ConfirmationDu { get; set; }
    public DateOnly? ConfirmationAu { get; set; }
    public string Article { get; set; } = "";
    public string ReferenceImprimee { get; set; } = "";

    // Type de commande : les deux cochés (ou aucun) = pas de filtre
    public bool Appels { get; set; } = true;
    public bool CommandesFermes { get; set; } = true;

    // Type de message (EDTYPM 1, 2, 3) ; aucun coché = tous, complément (4) compris
    public bool Nouveau { get; set; }
    public bool Modification { get; set; }
    public bool Suppression { get; set; }

    // Statuts (EDSTAT) ; aucun coché = tous
    public bool EnAttente { get; set; } = true;
    public bool Validee { get; set; } = true;
    public bool Confirmee { get; set; }
    public bool Anomalie { get; set; } = true;
    public bool NouvelleReference { get; set; } = true;
    public bool NonCouvert { get; set; } = true;
    public bool Supprimee { get; set; }

    // Lignes entièrement livrées : écartées sauf si coché (le WinDev les retirait de la grille après lecture)
    public bool Livrees { get; set; }

    public CriteresEdi Copier() => (CriteresEdi)MemberwiseClone();

    // Codes EDSTAT des statuts cochés (VA + VM pour « Validée », CO + CM pour « Confirmée »)
    public IReadOnlyList<string> Statuts()
    {
        var s = new List<string>();
        if (EnAttente) s.Add("AT");
        if (Validee) s.AddRange(["VA", "VM"]);
        if (Confirmee) s.AddRange(["CO", "CM"]);
        if (Anomalie) s.Add("AN");
        if (NouvelleReference) s.Add("NR");
        if (NonCouvert) s.Add("NC");
        if (Supprimee) s.Add("SU");
        return s;
    }

    public IReadOnlyList<string> TypesMessage()
    {
        var t = new List<string>();
        if (Nouveau) t.Add("1");
        if (Modification) t.Add("2");
        if (Suppression) t.Add("3");
        return t;
    }
}

// Tronque : plus de lignes que le garde-fou ; ce sont alors les plus récentes qui sont gardées
public sealed record ResultatTableauBordEdi(IReadOnlyList<LigneEdi> Lignes, bool Tronque);

public enum LivraisonEdi { AucuneLigne, NonLivree, PartiellementLivree, Livree }

// Ligne EDI100 et cumul des lignes NetPrint rattachées (EDI105) à toutes les versions de la même commande / poste du client
// (comme le WinDev : un ORDCHG reprend les appels du ORDERS)
public sealed record LigneEdi(
    long Id, int CompteGeneral, int CompteClient, string IdentifiantClient, string MotDirecteur, string NomClient, string Assistante,
    string TypeMessage, DateTime? Reception, string Commande, string Poste, string Contrat, DateOnly? DateCommande,
    string Approvisionneur, string ReferenceImprimee, string Article, string Indice, string Designation, long Quantite,
    DateOnly? DateLivraison, string LieuLivraison, string VilleLivraison, decimal Prix, string UnitePrix, bool ErreurPrix,
    string Reponse, DateTime? DateStatut, string Statut, string Anomalie, DateTime? EmissionMessage, string ObservationAppro,
    int Produit, long EmballagePar, string Famille, long QuantiteRepondue, DateOnly? DateRepondue, bool AvecEcart, bool AFabriquer,
    DateTime? Confirmation, int LignesLiees, int LignesSoldees, long QuantiteLiee, long QuantiteLivree)
{
    public bool EstAppel => Contrat != "";
    public string NumeroAppel => CodesEdi.NumeroAppel(Commande, Poste);

    // Couleurs du WinDev : orange foncé = livrée (Σ livré ≥ Σ commandé des lignes liées), bleu clair = partiellement
    public LivraisonEdi Livraison =>
        LignesLiees == 0 ? LivraisonEdi.AucuneLigne
        : QuantiteLivree >= QuantiteLiee ? LivraisonEdi.Livree
        : QuantiteLivree > 0 ? LivraisonEdi.PartiellementLivree
        : LivraisonEdi.NonLivree;

    // Client : son mot directeur s'il est trouvé, sinon l'identifiant EDI (EAN) reçu
    public string Client => CompteClient != 0 ? (MotDirecteur != "" ? MotDirecteur : NomClient) : IdentifiantClient;
}

// Fiche d'une ligne EDI : la ligne, l'adresse de livraison (A500F si le n° d'adresse est connu, sinon celle reçue), les autres
// messages de la même commande / poste, les lignes NetPrint rattachées et leurs BL, les lignes qui portent le n° d'appel
// « commande-poste » sans être rattachées (mode sans Analyse)
public sealed record FicheLigneEdi(
    LigneEdi Ligne, int NumeroAdresse, IReadOnlyList<string> Adresse, string IdentifiantFournisseur, string IdentifiantMessage,
    string GlnClient, string GlnFournisseur, IReadOnlyList<LigneEdi> AutresMessages, IReadOnlyList<LigneRattacheeEdi> Rattachees,
    IReadOnlyList<LivraisonLigneEdi> Livraisons, IReadOnlyList<LigneRattacheeEdi> NonRattachees);

// Ligne NEG100 : LigneOrigine = ligne « à la demande » de l'appel (EDI105.LELIGAD, 0 pour un simple rattachement) ;
// IdEdi = message EDI qui la rattache (0 pour une ligne non rattachée)
public sealed record LigneRattacheeEdi(
    long IdEdi, int Commande, string Cle, int Ligne, int LigneOrigine, string NumeroAppel, string Article, string Indice,
    long Quantite, long Livree, DateOnly? DateLivraison, bool Soldee, decimal Prix, string Unite, int Adresse);

public sealed record LivraisonLigneEdi(int Bl, DateOnly? Date, int Commande, string Cle, int Ligne, long Quantite);

// Codes EDI100 (fiche §1) et n° d'appel NetPrint
public static class CodesEdi
{
    public static string LibelleStatut(string code) => code switch
    {
        "AT" => "En attente",
        "VA" => "Validée",
        "VM" => "Validée avec modification",
        "CO" => "Confirmée",
        "CM" => "Confirmée avec modification",
        "AN" => "Anomalie",
        "NR" => "Nouvelle référence",
        "NC" => "Non couvert",
        "SU" => "Supprimée",
        _ => code,
    };

    public static string LibelleMessage(string code) => code switch
    {
        "1" => "Nouvelle commande",
        "2" => "Modification",
        "3" => "Suppression",
        "4" => "Complément",
        _ => code,
    };

    // N° d'appel porté par les lignes NEG100 (DNAPPE) : « commande EDI - poste en nombre » (« 4302458036-10 » pour le poste
    // « 00010 »), comme Val() du WinDev : un poste non numérique donne 0 ; coupé aux 15 caractères de DNAPPE (sinon la
    // recherche des lignes au n° d'appel ne trouverait rien pour une commande longue)
    public const int LongueurNumeroAppel = 15;

    public static string NumeroAppel(string commande, string poste)
    {
        var numero = NumeroAppelComplet(commande, poste);
        return numero.Length <= LongueurNumeroAppel ? numero : numero[..LongueurNumeroAppel];
    }

    // N° d'appel coupé : deux postes de la commande peuvent alors donner le même (aucun cas sur NP11F, au plus 16 caractères)
    public static bool NumeroAppelAmbigu(string commande, string poste) => NumeroAppelComplet(commande, poste).Length > LongueurNumeroAppel;

    private static string NumeroAppelComplet(string commande, string poste)
    {
        var chiffres = new string(poste.Trim().TakeWhile(char.IsAsciiDigit).ToArray());
        var n = chiffres.Length > 0 && long.TryParse(chiffres, out var v) ? v : 0;
        return $"{commande.Trim()}-{n}";
    }
}

internal sealed class TableauBordEdiService(TableauBordEdiDb2 donnees, IDroits droits, IUtilisateurCourant utilisateur)
    : ITableauBordEdi
{
    public async Task<ResultatTableauBordEdi> RechercherAsync(CriteresEdi criteres, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var c = Normaliser(criteres);
        // Représentant imposé : celui des commandes
        var impose = await droits.RepresentantImposeAsync(ct);
        var (lignes, tronque) = await donnees.RechercherAsync(u.Societe, c, impose, ct);
        return new(lignes, tronque);
    }

    public async Task<FicheLigneEdi?> LireAsync(long id, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var impose = await droits.RepresentantImposeAsync(ct);
        return await donnees.LireAsync(u.Societe, id, impose, ct);
    }

    internal static CriteresEdi Normaliser(CriteresEdi criteres)
    {
        var c = criteres.Copier();
        c.Assistante = c.Assistante.Trim().ToUpperInvariant();
        c.Commande = c.Commande.Trim();
        c.Poste = c.Poste.Trim();
        c.Article = c.Article.Trim().ToUpperInvariant();
        c.ReferenceImprimee = c.ReferenceImprimee.Trim().ToUpperInvariant();
        if (c.CompteClient is > 0 && c.CompteGeneral is not > 0)
            throw new RegleMetierException("Saisissez le compte général du client.");
        if (c.ReceptionDu > c.ReceptionAu)
            throw new RegleMetierException("La date de début de réception est postérieure à la date de fin.");
        if (c.ConfirmationDu > c.ConfirmationAu)
            throw new RegleMetierException("La date de début de confirmation est postérieure à la date de fin.");
        return c;
    }
}

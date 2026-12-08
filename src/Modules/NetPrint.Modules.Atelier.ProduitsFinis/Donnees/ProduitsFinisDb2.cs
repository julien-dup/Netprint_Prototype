using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;
using NetPrint.Modules.Atelier.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Donnees;

// =====================================================================
// Tablette « Produits finis » : lectures DB2. Règles et requêtes reprises du service PHP rest_netprint (contrôleur
// ArticlesControllerGRAPPG : PPGcontroleSSCC, GRAGetEntite…), mais paramétrées (le PHP concatène les valeurs) et
// toujours limitées à la société de la session (le PHP l'oublie parfois). La connexion, les comptes USERS_TAB et les
// paramètres de la société sont lus par le socle (AtelierDb2 de NetPrint.Modules.Atelier).
// =====================================================================

// Unité lue pour un contrôle (PPGcontroleSSCC) ; Transit : son emplacement est un emplacement de transit (STO050.ESOPT2 = O)
internal sealed record UniteLue(
    string Sscc, string Statut, decimal Quantite, string PaletteGroupee, UniteControlee Unite, bool Transit = false);

internal sealed partial class ProduitsFinisDb2(IConfiguration config, ILogger<ProduitsFinisDb2> journal, VersionsDeclarees versions)
    : AtelierDb2(config, journal, versions)
{
    // Droits AUTO_* de USERS_TAB lus par PPGlogin (GRAPPG) : nom renvoyé au terminal → colonne (déclarés au socle avec la version PPG). AUTO_PARAM (paramétrage du
    // terminal) n'est pas repris : les paramètres sont ceux de la société (SAASPARDEF / SAASPARVAL, domaine ATELIER).
    public static readonly IReadOnlyDictionary<string, string> ColonnesDroits = new Dictionary<string, string>
    {
        [DroitsAtelier.DeclarationFab] = "AUTO_DECLARATION_FAB",
        [DroitsAtelier.EnvoiLog] = "AUTO_ENVOILOG",
        [DroitsAtelier.ReceptionDestockage] = "AUTO_RECEPDESTOCK",
        [DroitsAtelier.ReceptionLog] = "AUTO_RECEPLOG",
        [DroitsAtelier.RangementLog] = "AUTO_RANGELOG",
        [DroitsAtelier.GroupeRef] = "AUTO_GROUPEREF",
        [DroitsAtelier.SortiePrepa] = "AUTO_SORTIE_PREPA",
        [DroitsAtelier.Expedition] = "AUTO_EXPE",
        [DroitsAtelier.Destock] = "AUTO_DESTOCK",
        [DroitsAtelier.Consultation] = "AUTO_CONSULTATION",
        [DroitsAtelier.Destruction] = "AUTO_DESTRUCTION",
        [DroitsAtelier.TransfertSurplus] = "AUTO_TRANSFERT_SURPLUS",
        [DroitsAtelier.Inventaire] = "AUTO_INVENTAIRE",
    };

    // ---------- Unités (PROD_ENTITE) ----------

    // Fiche d'une unité (GRAGetEntite) : SSCC de moins de 9 caractères complété de zéros à gauche ; palette groupée « G » :
    // la palette et ses unités (PALETTE_GROUP), sinon l'unité si elle n'est pas sortie / détruite (statut 6)
    public async Task<FicheUnite?> FicheAsync(OdbcConnection cnx, int societe, string sscc, CancellationToken ct)
    {
        if (sscc.Length < 9) sscc = sscc.PadLeft(9, '0');
        var groupee = sscc.StartsWith('G');
        var filtre = groupee
            ? "a.SOCIETE = ? AND (a.PALETTE_GROUP = ? OR a.NUMERO_SSCC = ?)"
            : "a.SOCIETE = ? AND a.STATUT <> '6' AND a.NUMERO_SSCC = ?";
        object?[] valeurs = groupee ? [societe, sscc, sscc] : [societe, sscc];
        var unites = new List<UniteAtelier>();
        var dateGroupage = "";
        await using (var rd = await Lire(cnx, $"""
            SELECT {ColonnesUnite}
            FROM {JointuresUnite}
            WHERE {filtre}
            ORDER BY CASE WHEN a.NUMERO_SSCC = CAST(? AS CHAR(26)) THEN 0 ELSE 1 END, a.NUMERO_SSCC
            """, ct, [.. valeurs, sscc]))
        {
            while (await rd.ReadAsync(ct))
            {
                var u = LireUnite(rd);
                if (groupee && u.Sscc == sscc) dateGroupage = u.DateFabrication;
                unites.Add(u);
            }
        }
        return unites.Count == 0 ? null : new FicheUnite(groupee, dateGroupage, unites);
    }

    // Colonnes et jointures d'une unité et de ce qui l'entoure (GRAGetEntite, getUnitesEmplacements), lues par LireUnite
    private const string ColonnesUnite = """
        a.NUMERO_SSCC, a.STATUT, b.ARFIMP, b.ADES, a.ARTICLE, a.INDICE, d.CNOM, a.NUMERO_OF, a.CLE_OF, c.CCDES1, c.CCDES2,
        a.QUANTITE_EX, a.DATE_HEURE_FABRICATION, a.DEPOT, CASE WHEN a.DEPOT = 0 THEN '' ELSE e.DDIR END, a.EMPLACEMENT,
        a.OPERATEUR_FABRICATION, a.OPERATEUR_MISE_EN_STOCK, a.OPERATEUR_SORTIE_STOCK, a.NUMERO_COLISAGE, f.OPERATEUR_COLISAGE,
        a.NUMERO_OPR, h.ODNCDE, h.ODNCLE, a.NUMERO_BL,
        CASE WHEN g.HDEXAA IS NULL THEN 0 ELSE g.HDEXAA * 10000 + g.HDEXMM * 100 + g.HDEXJJ END,
        a.BL_RETOUR, a.PALETTE_GROUP, a.DATE_ENT_STOCK, a.DATE_SOR_STOCK, a.SSCC_RETOUR, a.CDT_FINAL, a.SSCC_ORIGINE
        """;

    private const string JointuresUnite = """
        {b}.PROD_ENTITE a
        LEFT OUTER JOIN {b}.SPF010 b ON a.SOCIETE = b.RSOC AND a.ARTICLE = b.AARTIC AND a.INDICE = b.AINDIC
        LEFT OUTER JOIN {b}.AB001 c ON a.SOCIETE = c.RSOC AND a.NUMERO_OF = c.RDOSS AND a.CLE_OF = c.CCDCLE
        LEFT OUTER JOIN {b}.AA0003 d ON c.RSOC = d.RSOC AND c.RGEN = d.RGEN AND c.RCLI = d.RCLI
        LEFT OUTER JOIN {b}.B100F e ON a.SOCIETE = e.RSOC AND a.DEPOT = e.RDEP
        LEFT OUTER JOIN {b}.PROD_COLISAGE f ON a.SOCIETE = f.SOCIETE AND a.NUMERO_COLISAGE = f.NUMERO_COLISAGE AND a.NUMERO_OPR = f.NUMERO_OPR
        LEFT OUTER JOIN {b}.EXP009 g ON a.SOCIETE = g.RSOC AND a.NUMERO_BL = g.HNOBL
        LEFT OUTER JOIN {b}.OPR015 h ON a.SOCIETE = h.RSOC AND a.NUMERO_OPR = h.ODNUM AND a.NUMERO_LIGNE_OPR = h.ODNLIG
        """;

    private static UniteAtelier LireUnite(Lecteur rd) => new(
        Sscc: rd.Texte(0), Statut: rd.Texte(1), RefImprime: rd.Texte(2), Designation: rd.Texte(3), Article: rd.Texte(4),
        Indice: rd.Texte(5), Client: rd.Texte(6), NumeroOf: rd.Entier(7), CleOf: rd.Texte(8),
        DesignationDossier1: rd.Texte(9), DesignationDossier2: rd.Texte(10), Quantite: rd.Nombre(11),
        DateFabrication: rd.Date(12), Depot: rd.Entier(13), NomDepot: rd.Texte(14), Emplacement: rd.Texte(15),
        OperateurFabrication: rd.Texte(16), OperateurMiseEnStock: rd.Texte(17), OperateurPrepa: rd.Texte(18),
        NumeroColisage: rd.Entier(19), OperateurColisage: rd.Texte(20), NumeroOpr: rd.Entier(21),
        NumeroCommande: rd.Entier(22), CleCommande: rd.Texte(23), NumeroBl: rd.Entier(24), DateBl: rd.Date(25),
        BlRetour: rd.Texte(26), PaletteGroupee: rd.Texte(27), DateEntreeStockLog: rd.Date(28),
        DateSortieStockLog: rd.Date(29), SsccRetour: rd.Texte(30), ConditionnementFinal: rd.Texte(31),
        SsccOrigine: rd.Texte(32));

    // SSCC absent de PROD_ENTITE (contrôle d'existence de PPGcontroleSSCC) ; null si tous existent
    public async Task<string?> PremierAbsentAsync(OdbcConnection cnx, int societe, IReadOnlyList<string> sscc, CancellationToken ct)
    {
        var presents = new HashSet<string>(StringComparer.Ordinal);
        await using (var rd = await Lire(cnx, $"SELECT NUMERO_SSCC FROM {{b}}.PROD_ENTITE WHERE SOCIETE = ? AND NUMERO_SSCC IN ({Marques(sscc.Count)})",
                         ct, [societe, .. sscc]))
        {
            while (await rd.ReadAsync(ct)) presents.Add(rd.Texte(0));
        }
        return sscc.FirstOrDefault(s => !presents.Contains(s));
    }

    // Unités à contrôler (PPGcontroleSSCC) : article, OF et client (mot directeur), emplacement de transit, dans l'ordre de la
    // base ; avec le groupage : aussi les unités des palettes « G » listées (réception Kimmel)
    public async Task<List<UniteLue>> UnitesAsync(OdbcConnection cnx, int societe, IReadOnlyList<string> sscc, CancellationToken ct,
        bool avecGroupage = false)
    {
        var liste = new List<UniteLue>();
        var marques = Marques(sscc.Count);
        var filtre = avecGroupage ? $"(a.NUMERO_SSCC IN ({marques}) OR a.PALETTE_GROUP IN ({marques}))" : $"a.NUMERO_SSCC IN ({marques})";
        object?[] valeurs = avecGroupage ? [societe, .. sscc, .. sscc] : [societe, .. sscc];
        await using var rd = await Lire(cnx, $"""
            SELECT a.NUMERO_SSCC, a.STATUT, a.QUANTITE_EX, a.PALETTE_GROUP, a.ARTICLE, a.INDICE, b.ADES, b.ARFIMP, a.DEPOT,
                   a.EMPLACEMENT, a.NUMERO_OF, a.CLE_OF, d.CMODIR,
                   COALESCE((SELECT MAX(t.ESOPT2) FROM {"{b}"}.STO050 t WHERE t.RSOC = a.SOCIETE AND t.ESEMP = a.EMPLACEMENT), ' ')
            FROM {"{b}"}.PROD_ENTITE a
            LEFT OUTER JOIN {"{b}"}.SPF010 b ON a.SOCIETE = b.RSOC AND a.ARTICLE = b.AARTIC AND a.INDICE = b.AINDIC
            LEFT OUTER JOIN {"{b}"}.AB001 c ON a.SOCIETE = c.RSOC AND a.NUMERO_OF = c.RDOSS AND a.CLE_OF = c.CCDCLE
            LEFT OUTER JOIN {"{b}"}.AA0003 d ON c.RSOC = d.RSOC AND c.RGEN = d.RGEN AND c.RCLI = d.RCLI
            WHERE a.SOCIETE = ? AND {filtre}
            """, ct, valeurs);
        while (await rd.ReadAsync(ct))
        {
            var unite = new UniteControlee(
                Sscc: rd.Texte(0), Article: rd.Texte(4), Indice: rd.Texte(5), Designation: rd.Texte(6), RefImprime: rd.Texte(7),
                Depot: rd.Entier(8), Emplacement: rd.Texte(9), Quantite: rd.Nombre(2), NumeroOf: rd.Entier(10), CleOf: rd.Texte(11),
                Client: rd.Texte(12));
            liste.Add(new UniteLue(rd.Texte(0), rd.Texte(1), rd.Nombre(2), rd.Texte(3), unite, rd.Texte(13).Trim() == "O"));
        }
        return liste;
    }
}

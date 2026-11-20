using System.Data;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Copie (DOS500 option 03, SPCOP, indicateur 25) et renouvellement (option RN, SPRNV, indicateur 26) d'un dossier de
// fabrication (lot P2d), en une transaction :
//   1. n° et clé du nouveau dossier (NumerotationDossiersDb2 : GETDOSSIER de l'enseigne et de la catégorie du dossier copié) ;
//   2. en-tête : zones du dossier copié, saisies le jour même, quantité donnée, par le profil courant, compteur de dossiers du
//      client (IC) ; prix à 0 pour un OF ; les autres zones à leur valeur par défaut (dates de livraison, devis, solde,
//      facturation…), à compléter ensuite dans l'en-tête (écran P2a), sauf la date de livraison / mise à disposition, exigée ;
//      - copie : client au choix, nouveau n° de modèle (NK), BAT et maquette repris, pas de dossier précédent ;
//      - renouvellement : même client, même modèle, honoraires, livraison, facturation, interlocuteur repris ; BAT et maquette
//        à N ; dossier précédent = le dossier renouvelé, marqué « renouvelé » (CCTAGR = '*') ;
//      puis représentant, commission et fabricant du client (CreationDossierDb2) ;
//   3. détail technique recopié avec les constantes et les étiquettes (RecopieDossierDb2), éléments recalculés pour la quantité ;
//   4. marqueurs Direct Planning, journal NEG100E « C », audit EVE200 « CR ».
// ÉCART : le dossier est créé en un geste, puis son en-tête se complète (DOS500 faisait saisir l'en-tête avant la validation).
// Comme le RPG : plan de livraison à plusieurs lieux recopié avec ses quantités, zones de livraison du dossier copié même pour
// un autre client. Charge machine à la semaine de la date donnée à la création.
// =====================================================================
internal sealed class CopieDossierDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    // Zones recopiées dans les deux cas (SPCOP et SPRNV)
    private static readonly string[] ZonesCommunes =
    [
        "CCENSE", "CCAT", "CCSCAT", "CCDES1", "CCDES2", "CCLRFF", "CCHAFF", "CC3CFF", "CCLRFA", "CCHAFA", "CCODHT", "CCNCAH", "CCNCAR",
        "CCNEXL", "CCGACT", "CCEXPL", "CCEMBP", "CCECAL", "CCPORT", "CCLFAC", "CCFACT", "CCCAGL", "CCCAGD", "CCCADL", "CCCADD", "CCUNIT",
        "CCMON", "CCTYPC", "CCOPT3", "CCOPT4", "CCNORM", "CCOPT6", "CCPDSE", "CCCHEF", "CCCHEP", "CCQTOL", "CCTOLP", "CCBATR", "CCINDC",
        "CCADEV", "CCMACP", "CCMACS", "CCRFIM", "CCSTA1", "CCSTA2", "CCSTA3", "CCOP13",
    ];

    // Renouvellement seulement (SPRNV)
    private static readonly string[] ZonesRenouvellement =
        ["CCNOMH", "CCTXHO", "CCMTHO", "CCARC", "CCNBLV", "CCNBFR", "CGENF", "CCLIF", "CCRCVD", "CCMODL", "CCOPT7", "CCOPT8", "CCNINT", "CCTYPV"];

    // Prix de vente d'une commande simple, repris (un OF n'a pas de prix)
    private static readonly string[] Prix = ["CCPXVE", "CCPAVE", "CCPXQS", "CCPAQS", "CCPXCE", "CCPXCA"];

    // Dossier copiable : client et type ; null si absent
    public async Task<(int CompteGeneral, int CompteClient, string Type, decimal Quantite)?> SourceAsync(int societe, NumeroOf dossier,
        CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var rd = await Db2Production.Lire(cnx, null,
            $"SELECT RGEN, RCLI, CCTYPC, CCQTEC FROM {Bib}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?", ct, societe, dossier.Numero, dossier.Cle);
        return await rd.ReadAsync(ct) ? (rd.Entier(0), rd.Entier(1), rd.Texte(2), rd.Nombre(3)) : null;
    }

    public async Task<bool> ClientExisteAsync(int societe, int compteGeneral, int compteClient, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var rd = await Db2Production.Lire(cnx, null, $"SELECT 1 FROM {Bib}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?", ct,
            societe, compteGeneral, compteClient);
        return await rd.ReadAsync(ct);
    }

    public async Task<NumeroOf> CopierAsync(int societe, string profil, NumeroOf source, bool renouvellement, int compteGeneral, int compteClient,
        long quantite, DateOnly date, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var valide = false;
        try
        {
            var cree = await CopierDansAsync(cnx, tx, Bib, NumerotationDossiersDb2.CleCalculee(config, societe), societe, profil, source, renouvellement,
                compteGeneral, compteClient, quantite, date, DateTime.Now, ct);
            await tx.CommitAsync(ct);
            valide = true;
            return cree;
        }
        finally
        {
            if (!valide) await tx.RollbackAsync(CancellationToken.None);
        }
    }

    // Copie dans une transaction fournie (les tests l'annulent ensuite)
    internal static async Task<NumeroOf> CopierDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, bool cleCalculee, int societe, string profil,
        NumeroOf source, bool renouvellement, int compteGeneral, int compteClient, long quantite, DateOnly date, DateTime maintenant, CancellationToken ct)
    {
        async Task Executer(string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // Dossier copié, verrouillé (un renouvellement le marque) ; type et renouvellement revérifiés sous le verrou
        string enseigne, categorie, type, bat, maquette;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT CCENSE, CCAT, CCTYPC, CCBAT, CCMODC, CCTAGR FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?
            WITH RS USE AND KEEP EXCLUSIVE LOCKS
            """, ct, societe, source.Numero, source.Cle))
        {
            if (!await rd.ReadAsync(ct)) throw new RegleMetierException($"Le dossier {source.Libelle} n'existe plus.");
            (enseigne, categorie, type, bat, maquette) = (rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Texte(4));
            if (type is not ("1" or "2")) throw new RegleMetierException($"Le dossier {source.Libelle} est une commande : il ne se copie pas ici.");
            // ÉCART : DOS500 laissait renouveler plusieurs fois le même dossier (la chaîne des dossiers précédents se divisait)
            if (renouvellement && rd.Texte(5) == "*")
                throw new RegleMetierException($"Le dossier {source.Libelle} a déjà été renouvelé : renouvelez le dernier dossier de la série.");
        }
        string edition = " ", editionQuantite = " ";
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT PDEDTD, PDEDIQ FROM {b}.DOS005 WHERE RSOC = ?", ct, societe))
            if (await rd.ReadAsync(ct)) (edition, editionQuantite) = (Blanc(rd.Texte(0)), Blanc(rd.Texte(1)));

        var cree = await NumerotationDossiersDb2.AttribuerAsync(cnx, tx, b, societe, enseigne, categorie, compteGeneral, compteClient, cleCalculee, ct);
        if (await RecopieDevisDb2.DetailExistantAsync(cnx, tx, b, societe, cree.Numero, cree.Cle, ct) is { } reste)
            throw new RegleMetierException($"Le n° attribué {cree.Libelle} a déjà du détail technique ({reste}, reste d'un ancien dossier) : "
                + "copie refusée, à vérifier.");
        var compteur = await Db2Production.CompteurSuivantAsync(cnx, tx, b, societe, "IC", OuvertureOfDb2.Argument(enseigne, compteClient), ct);

        // En-tête : zones reprises du dossier copié, puis celles de la création
        var reprises = ZonesCommunes.Concat(renouvellement ? ZonesRenouvellement : []).Concat(type == "2" ? [] : Prix).ToList();
        var imposees = new List<(string Colonne, object? Valeur)>
        {
            ("RSOC", societe), ("RDOSS", cree.Numero), ("CCDCLE", cree.Cle), ("RGEN", compteGeneral), ("RCLI", compteClient),
            ("CCQTEC", quantite), ("CCDATA", maintenant.Year), ("CCDATM", maintenant.Month), ("CCDATJ", maintenant.Day),
            ("CCPROF", profil.ToUpperInvariant()), ("CCCPTC", compteur), ("CCEDIT", edition), ("CCEDIQ", editionQuantite),
            ("CCBAT", renouvellement ? "N" : Blanc(bat)), ("CCMODC", renouvellement ? "N" : Blanc(maquette)),
        };
        if (renouvellement) imposees.AddRange([("CCDOSP", source.Numero), ("CCCLEP", source.Cle)]);
        else imposees.AddRange([("CCARC", "C"), ("CCMODL", await Db2Production.CompteurSuivantAsync(cnx, tx, b, societe, "NK", " ", ct))]);

        var colonnes = await TablesDb2.ColonnesAsync(cnx, tx, b, "AB001", ct, strict: false);
        var types = imposees.ToDictionary(i => i.Colonne, i => colonnes[i.Colonne]);
        var liste = imposees.Select(i => i.Colonne).Concat(reprises).ToList();
        await Executer($"""
            INSERT INTO {b}.AB001 ({string.Join(", ", liste)})
            SELECT {string.Join(", ", imposees.Select(i => TablesDb2.Cast(types[i.Colonne])).Concat(reprises))}
            FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?
            """, [.. imposees.Select(i => i.Valeur), societe, source.Numero, source.Cle]);
        await CreationDossierDb2.ZonesDuClientAsync(cnx, tx, b, societe, profil, cree.Numero, cree.Cle, ct);
        var (annee, semaine) = await CreationDossierDb2.DateAsync(cnx, tx, b, societe, cree.Numero, cree.Cle, date, ct);

        // Détail technique, avec les constantes et les étiquettes ; éléments recalculés pour la quantité
        await RecopieDossierDb2.RecopierAsync(cnx, tx, b, societe, new RecopieDossierDb2.Dossier(source.Numero, source.Cle),
            new RecopieDossierDb2.Dossier(cree.Numero, cree.Cle), semaine, annee, copie: true, versOf: type == "2", ct);
        await RecalculElementsDb2.RecalculerAsync(cnx, tx, b, societe, cree.Numero, cree.Cle, ct);

        if (renouvellement)
            await Executer($"UPDATE {b}.AB001 SET CCTAGR = '*' WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?", societe, source.Numero, source.Cle);

        var nouveau = new EnteteDossierSaisie
        {
            Numero = cree.Numero, Cle = cree.Cle, Type = type == "1" ? TypeDossier.CommandeSimple : TypeDossier.Of, Bat = !renouvellement && bat == "O",
        };
        await MarqueursAgendaDb2.MarqueursAsync(cnx, tx, b, societe, nouveau, cree.Cle, maintenant, ct);
        await CreationDossierDb2.JournalCreationAsync(cnx, tx, b, societe, profil, cree.Numero, cree.Cle, maintenant, ct);
        await CreationDossierDb2.AuditAsync(cnx, tx, b, societe, profil, cree.Numero, cree.Cle, ct);
        return cree;
    }

    private static string Blanc(string v) => v == "" ? " " : v;

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return cnx;
    }
}

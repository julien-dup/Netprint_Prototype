using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Ouverture d'un OF demandé (DOS500, création depuis un dossier temporaire, origine L ; lots P2b et P2c), source : un devis
// client, le dossier précédent (RecopieDossierDb2) ou la fiche produit (RecopieFicheProduitDb2). Tout en une transaction, audit compris (le RPG n'en avait pas) : les
// tables du détail et EVE200 doivent être journalisées (script db/db2/20261114-1200, sinon SQL7008, signalé clairement). Ordre :
//   1. en-tête AB001 recopié de la demande AB001T (même n° et même clé), type 2, BAT / maquette / BAT machine à N ;
//      depuis le dossier précédent : formats, façonnage, livraison, facturation, machines… de ce dossier, sans devis, BAT
//      demandé si ce dossier a un BAG ; représentant et commission du client (AA0003, sinon taux du représentant B000F),
//      fabricant : initiales de l'utilisateur si SOP13 = 2 ou 3, sinon celles du client ; depuis un devis, avec devis,
//      prix de vente à 0 (R34, un OF n'a pas de prix), complété par le devis (D5000F : fabricant si SOP13 ≠ 3, formats,
//      emballage, représentant et commission, honoraires, poids, réf. imprimé, interlocuteur s'il manque, semaine, livraison,
//      façonnage ; nombre de plis DEPLI NUMERIC(3,1) dans CCEXPL CHAR(1) par MOVE : son dernier chiffre, d'où les « 0 » des
//      anciens OF) et les machines (premières opérations d'impression RO / RM / RP du devis) ; BAT demandé si un BAG existe
//      déjà (AB009) ; compteur de dossiers du client (AA00082 IC) ;
//   2. détail technique recopié du devis (RecopieDevisDb2) ou du dossier précédent (RecopieDossierDb2), juste après l'en-tête
//      (le plan de livraison et le recalcul le lisent) ; depuis le dossier précédent, éléments recalculés pour la quantité de
//      l'OF (SPRECE, RecalculElementsDb2 : ne lit que l'en-tête et les éléments, donc avant les étapes 3 et 4). ÉCART : DOS500 recalcule aussi
//      après la recopie d'un devis, mais 96 % des OF de NP11F ouverts depuis un devis ont les tours du devis (arrondis au-dessus
//      par DEV100) : ils sont gardés ;
//   3. articles à fabriquer (AB0020) : date de fin de fabrication = date de livraison de la demande ; quantité en commande du
//      stock (AK00F) recalculée comme STOCK04 pour chaque article stocké lancé, ou position créée (R45) ;
//   4. demande AB001T supprimée ; marqueurs DIR100, historique DOS040 si la demande est antérieure au jour ; audit EVE200 « CR ».
// =====================================================================
internal sealed class OuvertureOfDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync(ct);
        return cnx;
    }

    // Demandes d'OF à ouvrir (AB001T), plus récentes d'abord ; représentant imposé respecté
    public async Task<IReadOnlyList<OfAOuvrir>> DemandesAsync(int societe, int? representant, int? numero, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        var w = new List<string> { "t.RSOC = ?" };
        var v = new List<object?> { societe };
        if (representant is { } r) { w.Add("t.CCREP = ?"); v.Add(r); }
        if (numero is > 0) { w.Add("t.RDOSS = ?"); v.Add(numero); }
        await using var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT t.RDOSS, t.CCDCLE, t.RGEN, t.RCLI, c.CNOM, t.CCDES1, t.CCDES2, t.CCQTEC, t.CCDATA, t.CCDATM, t.CCDATJ,
                   t.CCDTLA, t.CCDTLM, t.CCDTLJ, t.CCDEV, t.CCVERS, t.CCHYP, t.CCDOSP, t.CCCLEP, t.CCMODL,
                   (SELECT MIN(DIGITS(l.LADOSC) CONCAT l.LACLDC) FROM {b}.AB0020 l
                     WHERE l.RSOC = t.RSOC AND l.RDOSS = t.RDOSS AND l.LADCLE = t.CCDCLE AND l.LADOSC <> 0),
                   (SELECT COUNT(*) FROM {b}.AB0020 l WHERE l.RSOC = t.RSOC AND l.RDOSS = t.RDOSS AND l.LADCLE = t.CCDCLE)
            FROM {b}.AB001T t
            LEFT OUTER JOIN {b}.AA0003 c ON c.RSOC = t.RSOC AND c.RGEN = t.RGEN AND c.RCLI = t.RCLI
            WHERE {string.Join(" AND ", w)}
            ORDER BY t.RDOSS DESC, t.CCDCLE
            FETCH FIRST {LimitesRecherche.Maximum} ROWS ONLY
            """, ct, [.. v]);
        var liste = new List<OfAOuvrir>();
        while (await rd.ReadAsync(ct))
            liste.Add(new OfAOuvrir(
                rd.Entier(0), rd.Texte(1), rd.Entier(2), rd.Entier(3), rd.Texte(4), $"{rd.Texte(5)} {rd.Texte(6)}".Trim(), (long)rd.Nombre(7),
                BaseDb2.Date(rd.Entier(8), rd.Entier(9), rd.Entier(10)), BaseDb2.Date(rd.Entier(11), rd.Entier(12), rd.Entier(13)),
                rd.Entier(14) > 0 ? new DevisSource(rd.Entier(14), rd.Entier(15), rd.Entier(16)) : null,
                rd.Entier(17) > 0 ? new DossierPrecedentSource(rd.Entier(17), rd.Texte(18)) : null, rd.Entier(19),
                ConsultationDossiersDb2.CommandeDuLot(rd.Texte(20)), rd.Entier(21)));
        return liste;
    }

    // Le dossier existe-t-il ?
    public async Task<bool> DossierExisteAsync(int societe, DossierPrecedentSource dossier, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var rd = await Db2Production.Lire(cnx, null, $"SELECT 1 FROM {Bib}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?", ct,
            societe, dossier.Numero, dossier.Cle);
        return await rd.ReadAsync(ct);
    }

    // Dernier dossier d'un modèle (AB001L3 lu à rebours : n° puis clé les plus grands)
    public async Task<DossierPrecedentSource?> DernierDossierDuModeleAsync(int societe, int modele, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT RDOSS, CCDCLE FROM {Bib}.AB001 WHERE RSOC = ? AND CCMODL = ? ORDER BY RDOSS DESC, CCDCLE DESC FETCH FIRST 1 ROW ONLY
            """, ct, societe, modele);
        return await rd.ReadAsync(ct) ? new DossierPrecedentSource(rd.Entier(0), rd.Texte(1)) : null;
    }

    // La fiche produit existe-t-elle ?
    public async Task<bool> FicheExisteAsync(int societe, int fiche, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var rd = await Db2Production.Lire(cnx, null, $"SELECT 1 FROM {Bib}.MOD010 WHERE RSOC = ? AND RMODEL = ? FETCH FIRST 1 ROW ONLY", ct,
            societe, fiche);
        return await rd.ReadAsync(ct);
    }

    // Le devis client existe-t-il ?
    public async Task<bool> DevisExisteAsync(int societe, DevisSource devis, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT 1 FROM {Bib}.D5000F WHERE RSOC = ? AND RCOUT = 'C' AND RDEV = ? AND RVERS = ? AND RHYPO = ?
            """, ct, societe, devis.Numero, devis.Version, devis.Hypothese);
        return await rd.ReadAsync(ct);
    }

    // Une seule transaction ; la demande y est verrouillée (une autre ouverture de la même demande attend, puis la trouve ouverte).
    // Demande d'un autre représentant que celui imposé : refusée comme absente.
    public async Task OuvrirAsync(int societe, string profil, string initialesProfil, int numero, string cle, SourceOf source, int? representant,
        CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var ouvert = false;
        try
        {
            await OuvrirDansAsync(cnx, tx, Bib, societe, profil, initialesProfil, numero, cle, source, DateTime.Now, ct, representant);
            await tx.CommitAsync(ct);
            ouvert = true;
        }
        catch (OdbcException ex) when (ex.Message.Contains("SQL7008"))
        {
            throw new RegleMetierException("Ouverture impossible : une table du détail des dossiers n'est pas journalisée sur cette base "
                + "(script db/db2/20261114-1200_journalisation_detail_dossiers.sql à appliquer). " + ex.Message);
        }
        finally
        {
            if (!ouvert) await tx.RollbackAsync(CancellationToken.None);
        }
    }

    // Ouverture dans une transaction fournie (les tests l'annulent ensuite)
    internal static async Task OuvrirDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string profil, string initialesProfil,
        int numero, string cle, SourceOf source, DateTime maintenant, CancellationToken ct, int? representant = null)
    {
        async Task<int> Executer(string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return await cmd.ExecuteNonQueryAsync(ct);
        }
        Task<DbDataReader> Lire(string sql, params object?[] valeurs) => Db2Production.Lire(cnx, tx, sql, ct, valeurs);

        // Demande à ouvrir, verrouillée ; refus si un dossier existe déjà sous ce n° et cette clé (le RPG recopiait alors le détail
        // sans écrire l'en-tête)
        int compteGeneral, compteClient, livraison, dateDossier, semaine, anneeSemaine;
        string enseigne, categorie;
        await using (var rd = await Lire($"""
            SELECT RGEN, RCLI, CCENSE, CCAT, CCDTLA * 10000 + CCDTLM * 100 + CCDTLJ, CCDATA * 10000 + CCDATM * 100 + CCDATJ, CCDTSS, CCDTSA
            FROM {b}.AB001T WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?{(representant is null ? "" : " AND CCREP = ?")}
            WITH RS USE AND KEEP EXCLUSIVE LOCKS
            """, representant is null ? [societe, numero, cle] : [societe, numero, cle, representant]))
        {
            if (!await rd.ReadAsync(ct))
                throw new RegleMetierException($"La demande d'OF {numero:00000}/{cle} n'existe plus (déjà ouverte ou supprimée) ou ne vous est pas accessible.");
            (compteGeneral, compteClient, enseigne, categorie, livraison, dateDossier, semaine, anneeSemaine) =
                (rd.Entier(0), rd.Entier(1), rd.Texte(2), rd.Texte(3), rd.Entier(4), rd.Entier(5), rd.Entier(6), rd.Entier(7));
        }
        await using (var rd = await Lire($"SELECT 1 FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?", societe, numero, cle))
            if (await rd.ReadAsync(ct)) throw new RegleMetierException($"Le dossier {numero:00000}/{cle} existe déjà : la demande ne peut pas être ouverte.");
        if (await RecopieDevisDb2.DetailExistantAsync(cnx, tx, b, societe, numero, cle, ct) is { } table)
            throw new RegleMetierException($"Le dossier {numero:00000}/{cle} a déjà du détail technique ({table}, reste d'un ancien dossier) : "
                + "l'OF ne peut pas être ouvert sans vérification.");

        // 1. En-tête : la demande telle quelle (colonnes communes), puis les zones de l'ouverture
        var communes = new List<string>();
        await using (var rd = await Lire($"""
            SELECT t.COLUMN_NAME FROM QSYS2.SYSCOLUMNS t
            WHERE t.TABLE_SCHEMA = ? AND t.TABLE_NAME = 'AB001T'
              AND EXISTS (SELECT 1 FROM QSYS2.SYSCOLUMNS a WHERE a.TABLE_SCHEMA = t.TABLE_SCHEMA AND a.TABLE_NAME = 'AB001' AND a.COLUMN_NAME = t.COLUMN_NAME)
            ORDER BY t.ORDINAL_POSITION
            """, b))
            while (await rd.ReadAsync(ct)) communes.Add(rd.Texte(0));
        var liste = string.Join(", ", communes);
        await Executer($"INSERT INTO {b}.AB001 ({liste}) SELECT {liste} FROM {b}.AB001T WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?", societe, numero, cle);

        var sop13 = "";
        await using (var rd = await Lire($"SELECT SOP13 FROM {b}.AA0007 WHERE RSOC = ?", societe))
            if (await rd.ReadAsync(ct)) sop13 = rd.Texte(0);
        // BAG déjà présent : pour ce n° (devis), pour le dossier précédent sinon (le RPG lisait AB009 avec la clé courante)
        var precedent = source as DossierPrecedentSource;
        var bag = false;
        await using (var rd = await Lire($"SELECT 1 FROM {b}.AB009 WHERE RSOC = ? AND RDOSS = ? AND F9DCLE = ? FETCH FIRST 1 ROW ONLY", societe,
                         precedent?.Numero ?? numero, precedent?.Cle ?? cle))
            bag = await rd.ReadAsync(ct);
        var compteur = await Db2Production.CompteurSuivantAsync(cnx, tx, b, societe, "IC", Argument(enseigne, compteClient), ct);

        // 1-2. En-tête et détail technique de la source
        if (source is DevisSource devisSource)
        {
            await EnteteDuDevisAsync(devisSource);
            await RecopieDevisDb2.RecopierAsync(cnx, tx, b, societe, numero, cle, categorie,
                new RecopieDevisDb2.Devis(devisSource.Numero, devisSource.Version, devisSource.Hypothese), ct);
        }
        else if (precedent is not null)
        {
            await EnteteDuPrecedentAsync(precedent);
            await RecopieDossierDb2.RecopierAsync(cnx, tx, b, societe, new RecopieDossierDb2.Dossier(precedent.Numero, precedent.Cle),
                new RecopieDossierDb2.Dossier(numero, cle), semaine, anneeSemaine, ct);
            await RecalculElementsDb2.RecalculerAsync(cnx, tx, b, societe, numero, cle, ct);
        }
        else if (source is FicheProduitSource fiche)
        {
            await EnteteDeLaFicheAsync(fiche);
            string categorieFiche;
            await using (var rd = await Lire($"SELECT CCAT FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?", societe, numero, cle))
                categorieFiche = await rd.ReadAsync(ct) ? rd.Texte(0) : categorie;
            await RecopieFicheProduitDb2.RecopierAsync(cnx, tx, b, societe, fiche.Fiche, numero, cle, categorieFiche,
                fiche.Devis is { } dv ? (dv.Numero, dv.Version, dv.Hypothese) : null, ct);
            await RecalculElementsDb2.RecalculerAsync(cnx, tx, b, societe, numero, cle, ct);
        }
        else throw new RegleMetierException("Source du détail technique non prévue.");

        // 3. Articles à fabriquer et stock en commande
        await Executer($"UPDATE {b}.AB0020 SET LADTFF = ? WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ?", livraison, societe, numero, cle);
        await StockEnCommandeAsync(cnx, tx, b, societe, numero, cle, ct);

        // 4. Demande supprimée, marqueurs, historique d'un dossier antidaté
        await Executer($"DELETE FROM {b}.AB001T WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?", societe, numero, cle);
        var ouvert = new EnteteDossierSaisie { Numero = numero, Cle = cle, Type = TypeDossier.Of, Bat = bag };
        await MarqueursAgendaDb2.MarqueursAsync(cnx, tx, b, societe, ouvert, cle, maintenant, ct);
        if (BaseDb2.DateAAAAMMJJ(dateDossier) is { } dd && dd < DateOnly.FromDateTime(maintenant))
            await Executer($"""
                INSERT INTO {b}.DOS040 (RSOC, RDOSS, HICLE, HIGEN, HICLI, HIINAM, HITYPM, HIDTMA, HIDTMM, HIDTMJ, HIHEUR)
                SELECT CAST(? AS NUMERIC(4, 0)), CAST(? AS NUMERIC(5, 0)), CAST(? AS CHAR(1)), CAST(? AS NUMERIC(6, 0)), CAST(? AS NUMERIC(7, 0)),
                       CAST(? AS CHAR(3)), 'EN', CAST(? AS NUMERIC(4, 0)), CAST(? AS NUMERIC(2, 0)), CAST(? AS NUMERIC(2, 0)), CAST(? AS NUMERIC(6, 0))
                FROM SYSIBM.SYSDUMMY1
                WHERE NOT EXISTS (SELECT 1 FROM {b}.DOS040 WHERE RSOC = ? AND RDOSS = ? AND HICLE = ? AND HIDTMA = ? AND HIDTMM = ? AND HIDTMJ = ?
                                  AND HIHEUR = ?)
                """, societe, numero, cle, compteGeneral, compteClient, initialesProfil, maintenant.Year, maintenant.Month, maintenant.Day,
                Heure(maintenant), societe, numero, cle, maintenant.Year, maintenant.Month, maintenant.Day, Heure(maintenant));
        await AuditAsync(cnx, tx, b, societe, profil, numero, cle, ct);

        // ------------------------------------------------------------------
        // Depuis un devis : ses zones, machines de ses opérations d'impression
        async Task EnteteDuDevisAsync(DevisSource devis)
        {
            var (machine, machine2) = await MachinesAsync(cnx, tx, b, societe, devis, ct);

            // Zones de l'ouverture (DOS500 origine L avec devis), puis celles du devis
            await Executer($"""
                UPDATE {b}.AB001 a SET
                    CCTYPC = '2', CCBAT = ?, CCTBAT = ?, CCBATR = 'N', CCMODC = 'N', CCADEV = 'O', CCREL = ' ', CCQTOL = 0, CCMAQ = 'N', CCOPT9 = 'N',
                    CCDEV = ?, CCVERS = ?, CCHYP = ?, CCARC = 'C', CCPXVE = 0, CCPAVE = 0, CCPXQS = 0, CCPAQS = 0, CCPXCE = 0, CCPXCA = 0,
                    CCTCOM = 0, CCTAGS = ' ', CCPROF = ?, CCCPTC = ?, CCMACP = ?, CCMACS = ?,
                    (CCINAT, CCLRFF, CCHAFF, CC3CFF, CCLRFA, CCHAFA, CCODHT, CCNCAH, CCNCAR, CCNEXL, CCGACT, CCEXPL, CCEMBP, CCREP, CCTXCO,
                     CCNOMH, CCTXHO, CCMTHO, CCPDSE, CCRFIM, CCNINT, CCMON, CCDTSS, CCDTSA, CCCAGL, CCCAGD, CCCADL, CCCADD,
                     CCECAL, CCPORT, CCNBLV, CCLFAC, CCNBFR, CCFACT, CCESPM, CCOPT3, CCDOSP, CCCLEP, CCCHEF, CCCHEP) =
                    (SELECT CASE WHEN ? = '3' THEN a.CCINAT ELSE d.DEINAT END, d.DELRFF, d.DEHAFF, d.DE3CFF, d.DELRFA, d.DEHAFA, d.DECODH,
                            d.DENCAH, d.DENCAR, d.DELIPC, d.DETXGA, RIGHT(DIGITS(d.DEPLI), 1), d.DEEMBP, d.DEREPR, d.DETXRP, d.DENMHO, d.DETXHO, d.DEMTHO,
                            d.DEPDSE, d.DERFIM, CASE WHEN a.CCNINT = ' ' THEN d.DECONT ELSE a.CCNINT END, d.DEMON,
                            CASE WHEN d.DEDSCS <> 0 THEN d.DEDSCS ELSE d.DEDSDS END, CASE WHEN d.DEDSCS <> 0 THEN d.DEDSCA ELSE d.DEDSDA END,
                            d.DECAGL, d.DECAGD, d.DECADL, d.DECADD, d.DECLAL, d.DEPORT, d.DELIEU, d.DEFAC, d.DEFRAC, d.DEFATL, d.DEMOIS,
                            d.DEOPT3, d.DEDOSP, d.DECLEP, d.DECHEF, d.DECHEP
                     FROM {b}.D5000F d WHERE d.RSOC = a.RSOC AND d.RCOUT = 'C' AND d.RDEV = ? AND d.RVERS = ? AND d.RHYPO = ?)
                WHERE a.RSOC = ? AND a.RDOSS = ? AND a.CCDCLE = ?
                """, bag ? "O" : "N", bag ? "C" : " ", devis.Numero, devis.Version, devis.Hypothese, profil.ToUpperInvariant(), compteur,
                machine, machine2, sop13, devis.Numero, devis.Version, devis.Hypothese, societe, numero, cle);

        }

        // Depuis le dossier précédent (ou le dernier dossier du modèle) : ses zones, sans devis ; représentant et commission du client
        async Task EnteteDuPrecedentAsync(DossierPrecedentSource p)
        {
            await Executer($"""
                UPDATE {b}.AB001 a SET
                    CCTYPC = '2', CCBAT = ?, CCTBAT = ?, CCBATR = 'N', CCMODC = 'N', CCADEV = 'O', CCREL = ' ', CCQTOL = 0, CCMAQ = 'N', CCOPT9 = 'N',
                    CCDEV = 0, CCVERS = 0, CCHYP = 0, CCPXVE = 0, CCPAVE = 0, CCPXQS = 0, CCPAQS = 0, CCPXCE = 0, CCPXCA = 0,
                    CCTCOM = 0, CCTAGS = ' ', CCPROF = ?, CCCPTC = ?, CCDOSP = ?, CCCLEP = ?,   -- CCADEV = O comme DOS500 (origine L)
                    (CCLRFF, CCHAFF, CC3CFF, CCLRFA, CCHAFA, CCODHT, CCNCAH, CCNCAR, CCNEXL, CCGACT, CCEXPL, CCEMBP, CCNOMH, CCTXHO, CCMTHO, CCARC,
                     CCECAL, CCPORT, CCNBLV, CCLFAC, CCNBFR, CCFACT, CGENF, CCLIF, CCRCVD, CCINDC, CCMACP, CCMACS, CCRFIM, CCTYPV, CCOPT3, CCPDSE,
                     CCCAGL, CCCAGD, CCCADL, CCCADD) =
                    (SELECT p.CCLRFF, p.CCHAFF, p.CC3CFF, p.CCLRFA, p.CCHAFA, p.CCODHT, p.CCNCAH, p.CCNCAR, p.CCNEXL, p.CCGACT, p.CCEXPL, p.CCEMBP,
                            p.CCNOMH, p.CCTXHO, p.CCMTHO, p.CCARC, p.CCECAL, p.CCPORT, p.CCNBLV, p.CCLFAC, p.CCNBFR, p.CCFACT, p.CGENF, p.CCLIF,
                            p.CCRCVD, p.CCINDC, p.CCMACP, p.CCMACS, p.CCRFIM, p.CCTYPV, p.CCOPT3, p.CCPDSE, p.CCCAGL, p.CCCAGD, p.CCCADL, p.CCCADD
                     FROM {b}.AB001 p WHERE p.RSOC = a.RSOC AND p.RDOSS = ? AND p.CCDCLE = ?)
                WHERE a.RSOC = ? AND a.RDOSS = ? AND a.CCDCLE = ?
                """, bag ? "O" : "N", bag ? "C" : " ", profil.ToUpperInvariant(), compteur, p.Numero, p.Cle, p.Numero, p.Cle, societe, numero, cle);
            await ZonesDuClientAsync();
        }

        // Depuis la fiche produit : catégorie, désignation, formats, couleurs, sens de la fiche ; emballage de ses constantes ; le
        // reste à zéro ou à blanc (DOS500 l. 4305-4357) ; devis éventuel (gâches des éléments) passé en commande
        async Task EnteteDeLaFicheAsync(FicheProduitSource f)
        {
            // Gâche du dossier à 0 comme DOS500 (l. 4325) : celle du devis éventuel est portée par chaque élément (F3GACV)
            var modifies = await Executer($"""
                UPDATE {b}.AB001 a SET
                    CCTYPC = '2', CCBAT = ?, CCTBAT = ?, CCBATR = 'N', CCMODC = 'N', CCADEV = 'O', CCREL = ' ', CCQTOL = 0, CCMAQ = 'N', CCOPT9 = 'N',
                    CCDEV = ?, CCVERS = ?, CCHYP = ?, CCARC = 'C', CCPXVE = 0, CCPAVE = 0, CCPXQS = 0, CCPAQS = 0, CCPXCE = 0, CCPXCA = 0,
                    CCTCOM = 0, CCTAGS = ' ', CCPROF = ?, CCCPTC = ?, CCDOSP = 0, CCCLEP = ' ', CCMODL = ?,
                    CCNCAR = 0, CCGACT = 0, CCEXPL = '0', CCTXCO = 0, CCNOMH = ' ', CCTXHO = 0, CCMTHO = 0, CCECAL = ' ', CCPORT = ' ', CCNBLV = 0,
                    CCLFAC = ' ', CCNBFR = 0, CCFACT = ' ', CGENF = 0, CCLIF = 0, CCRCVD = ' ', CCINDC = ' ', CCMACP = ' ', CCMACS = ' ', CCRFIM = ' ',
                    CCTYPV = ' ', CCEMBP = COALESCE((SELECT k.M7EMBP FROM {b}.MOD070 k WHERE k.RSOC = a.RSOC AND k.RMODEL = ?), 0),
                    (CCAT, CCSCAT, CCDES1, CCDES2, CCLRFF, CCHAFF, CC3CFF, CCLRFA, CCHAFA, CCODHT, CCNCAH, CCNEXL, CCOPT3) =
                    (SELECT m.MCAT, m.MSCAT, m.MDES1, m.MDES2, m.MLRFF, m.MHAFF, m.M3CFF, m.MLRFA, m.MHAFA, m.MCODHT, m.MNCAH, m.MNEXL, m.MSENS
                     FROM {b}.MOD010 m WHERE m.RSOC = a.RSOC AND m.RMODEL = ? ORDER BY m.RINDIC FETCH FIRST 1 ROW ONLY)
                WHERE a.RSOC = ? AND a.RDOSS = ? AND a.CCDCLE = ? AND EXISTS (SELECT 1 FROM {b}.MOD010 x WHERE x.RSOC = a.RSOC AND x.RMODEL = ?)
                """, bag ? "O" : "N", bag ? "C" : " ", f.Devis?.Numero ?? 0, f.Devis?.Version ?? 0, f.Devis?.Hypothese ?? 0, profil.ToUpperInvariant(),
                compteur, f.Fiche, f.Fiche, f.Fiche, societe, numero, cle, f.Fiche);
            if (modifies == 0) throw new RegleMetierException($"La {f.Libelle} n'existe plus.");
            if (f.Devis is { } d)
                await RecopieDevisDb2.PasserEnCommandeAsync(cnx, tx, b, societe, new RecopieDevisDb2.Devis(d.Numero, d.Version, d.Hypothese), ct);
            await ZonesDuClientAsync();
        }

        // Zones du client (DOS500 au contrôle du client) : représentant et commission, fabricant ; revendeur et transport s'ils sont vides.
        // ÉCART : le représentant de la demande est gardé (celui du client seulement s'il manque), ce qui respecte le représentant
        // imposé de l'utilisateur ; DOS500 le remettait à 0 puis reprenait celui du client.
        async Task ZonesDuClientAsync()
        {
            var client =$"FROM {b}.AA0003 c WHERE c.RSOC = a.RSOC AND c.RGEN = a.RGEN AND c.RCLI = a.RCLI";
            string Client(string colonne) => $"(SELECT c.{colonne} {client})";
            await Executer($"""
                UPDATE {b}.AB001 a SET
                    CCREP = CASE WHEN a.CCREP <> 0 THEN a.CCREP ELSE COALESCE({Client("CREPRE")}, 0) END,
                    CCINAT = COALESCE(NULLIF(CASE WHEN CAST(? AS CHAR(1)) IN ('2', '3') THEN (SELECT MIN(i.ACINI) FROM {b}.AI00F i WHERE i.RPRF = ?)
                                                  ELSE {Client("CINAT")} END, ' '), a.CCINAT),
                    CCRCVD = CASE WHEN a.CCRCVD = ' ' THEN COALESCE({Client("CREVEN")}, ' ') ELSE a.CCRCVD END,
                    CCECAL = CASE WHEN a.CCECAL = ' ' THEN COALESCE({Client("CMODTR")}, ' ') ELSE a.CCECAL END
                WHERE a.RSOC = ? AND a.RDOSS = ? AND a.CCDCLE = ?
                """, sop13, profil.ToUpperInvariant(), societe, numero, cle);
            await Executer($"""
                UPDATE {b}.AB001 a SET CCTXCO = COALESCE((SELECT c.CTXCO {client} AND c.CTXCO <> 0),
                                                         (SELECT r.ITXCOM FROM {b}.B000F r WHERE r.RSOC = a.RSOC AND r.RREPR = a.CCREP), 0)
                WHERE a.RSOC = ? AND a.RDOSS = ? AND a.CCDCLE = ?
                """, societe, numero, cle);

        }
    }

    private static int Heure(DateTime d) => d.Hour * 10000 + d.Minute * 100 + d.Second;

    // Argument du compteur IC : enseigne puis n° de client (%CHAR, sans zéros de tête)
    internal static string Argument(string enseigne, int client) => ((enseigne == "" ? " " : enseigne) + client).TrimEnd();

    // Machines principale et secondaire : premières opérations d'impression (RO, RM, RP) des éléments du devis
    private static async Task<(string, string)> MachinesAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, DevisSource devis,
        CancellationToken ct)
    {
        var sections = new List<string>();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT SUBSTR(DDREF, 1, 3) FROM {b}.D60002
            WHERE RSOC = ? AND RCOUT = 'C' AND RDEV = ? AND RVERS = ? AND RHYPO = ? AND DDTYPL = 'O' AND RELMT < 31 AND DDREGL IN ('RO', 'RM', 'RP')
            ORDER BY RELMT, DDLIG
            """, ct, societe, devis.Numero, devis.Version, devis.Hypothese))
            while (await rd.ReadAsync(ct)) sections.Add(rd.Texte(0));
        return Machines(sections);
    }

    internal static (string Principale, string Secondaire) Machines(IReadOnlyList<string> sections)
    {
        var principale = sections.FirstOrDefault(s => s != "") ?? "";
        var secondaire = sections.FirstOrDefault(s => s != "" && s != principale) ?? "";
        return (principale == "" ? " " : principale, secondaire == "" ? " " : secondaire);
    }

    // Quantité en commande des articles lancés (R45 + STOCK04) au dépôt principal : position existante recalculée (reste à fabriquer
    // des OF ouverts, plus les commandes d'achat non soldées pour un stock de négoce / client N ou C) ; position créée pour un article
    // géré en stock qui n'en a pas. Comme STOCK04, toutes les lignes d'OF ouverts comptent (soldées comprises).
    // ÉCART : achats du même article et du même indice (STOCK04 lisait A1002L3 avec une clé décalée). Stock de matières ou de papier (M, P : STOCK04 ne relit que les achats) : quantité
    // lancée ajoutée, comme DOS500 avant l'appel de STOCK04.
    private static async Task StockEnCommandeAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        CancellationToken ct)
    {
        int depot = 0;
        string negoce = "", p1 = "", p2 = "", p3 = "", semiFini = "";
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT PSDEPP, PSTSNE, PSTSP1, PSTSP2, PSTSP3, PSTSSF FROM {b}.STO005 WHERE RSOC = ?", ct, societe))
            if (await rd.ReadAsync(ct)) (depot, negoce, p1, p2, p3, semiFini) = (rd.Entier(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Texte(4), rd.Texte(5));

        var articles = new List<(string Art, string Ind, decimal Lance, string Stock, string Famille, string SousFamille)>();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT l.LAART, l.LAIND, l.LAQTEC, s.ASTK, s.ATYPEA, s.ATYFAC, s.AFAM, s.ASFAM FROM {b}.AB0020 l
            JOIN {b}.SPF010 s ON s.RSOC = l.RSOC AND s.AARTIC = l.LAART AND s.AINDIC = l.LAIND
            WHERE l.RSOC = ? AND l.RDOSS = ? AND l.LADCLE = ? AND l.LAQTEC <> 0
            """, ct, societe, numero, cle))
            while (await rd.ReadAsync(ct))
            {
                if (rd.Texte(3) != "O") continue;   // GETTYPSTOC : article non géré en stock
                var stock = rd.Texte(4) switch
                {
                    "1" => negoce,
                    "2" => rd.Texte(5) switch { "2" => p2, "3" => p3, _ => p1 },
                    "3" => semiFini,
                    _ => "",
                };
                if (stock != "") articles.Add((rd.Texte(0), rd.Texte(1), rd.Nombre(2), stock, rd.Texte(6), rd.Texte(7)));
            }

        foreach (var a in articles)
        {
            var genre = "";
            await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT TSPOUM FROM {b}.AG00F WHERE RSOC = ? AND TSTSTO = ?", ct, societe, a.Stock))
                if (await rd.ReadAsync(ct)) genre = rd.Texte(0);
            object?[] cleStock = [societe, a.Stock, depot, a.Art, a.Ind];
            const string filtreStock = "RSOC = ? AND PRTSTO = ? AND PRDEP = ? AND PRREF = ? AND PRIND = ?";
            bool existe;
            await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT 1 FROM {b}.AK00F WHERE {filtreStock}", ct, cleStock))
                existe = await rd.ReadAsync(ct);
            if (!existe)
            {
                var maintenant = DateTime.Today;
                await using var cmd = Db2Production.Commande(cnx, tx, $"""
                    INSERT INTO {b}.AK00F (RSOC, PRTSTO, PRDEP, PRREF, PRIND, PRFAM, PRSFAM, PRQCDE, PRHAUT, PRLARG, PRPERI)
                    VALUES (?, ?, ?, ?, ?, ?, ?, ?, 0, 0, ?)
                    """, [.. cleStock, a.Famille, a.SousFamille, a.Lance, maintenant.Year * 100 + maintenant.Month]);
                await cmd.ExecuteNonQueryAsync(ct);
                continue;
            }
            string sql = genre is "M" or "P"
                ? $"UPDATE {b}.AK00F SET PRQCDE = PRQCDE + ? WHERE {filtreStock}"
                : $"""
                    UPDATE {b}.AK00F SET PRQCDE =
                        (SELECT COALESCE(SUM(CASE WHEN l.LAQTEC >= l.LAQTEF THEN l.LAQTEC - l.LAQTEF ELSE 0 END), 0) FROM {b}.AB0020 l
                         WHERE l.RSOC = ? AND l.LAART = ? AND l.LAIND = ?
                           AND EXISTS (SELECT 1 FROM {b}.AB001 d WHERE d.RSOC = l.RSOC AND d.RDOSS = l.RDOSS AND d.CCDCLE = l.LADCLE))
                        {(genre is "N" or "C" ? $"+ (SELECT COALESCE(SUM(c.CDQCD2 - c.CDQLI2), 0) FROM {b}.A1002 c WHERE c.RSOC = ? AND c.CDTSTO = ? AND c.CDDEP = ? AND c.CDREF = ? AND c.CDIND = ? AND c.CDSOLD = ' ' AND c.CDQCD2 > c.CDQLI2)" : "")}
                    WHERE {filtreStock}
                    """;
            object?[] valeurs = genre is "M" or "P" ? [a.Lance, .. cleStock]
                : genre is "N" or "C" ? [societe, a.Art, a.Ind, societe, a.Stock, depot, a.Art, a.Ind, .. cleStock]
                : [societe, a.Art, a.Ind, .. cleStock];
            await using (var cmd = Db2Production.Commande(cnx, tx, sql, valeurs))
                await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    // Audit EVE200 « CR » (EVE400), dans la transaction : n° de ligne MAX + 1, nouvel essai si un autre l'a pris entre-temps
    private static async Task AuditAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string profil, int numero, string cle,
        CancellationToken ct)
    {
        for (var essai = 1; ; essai++)
            try
            {
                await using var cmd = Db2Production.Commande(cnx, tx, $"""
                    INSERT INTO {b}.EVE200 (AMLIG, RSOC, AMTYPE, AMDATE, AMPROF, AMDOSS, AMDCLE)
                    SELECT COALESCE(MAX(AMLIG), 0) + 1, CAST(? AS NUMERIC(4, 0)), 'CR', CURRENT TIMESTAMP, CAST(? AS CHAR(10)),
                           CAST(? AS NUMERIC(5, 0)), CAST(? AS CHAR(1)) FROM {b}.EVE200
                    """, [societe, profil.ToUpperInvariant(), numero, cle]);
                await cmd.ExecuteNonQueryAsync(ct);
                return;
            }
            catch (OdbcException ex) when (essai < 3 && ex.Message.Contains("SQL0803"))
            {
                // clé en double : n° pris par une autre écriture, on recalcule
            }
    }
}

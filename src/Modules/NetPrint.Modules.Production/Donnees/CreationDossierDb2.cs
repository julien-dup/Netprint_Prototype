using System.Data.Odbc;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Écritures communes à toute création de dossier (ouverture d'un OF demandé, copie, renouvellement), dans la transaction :
//   - zones du client (DOS500 au contrôle du client) : représentant et commission, fabricant ; revendeur et transport s'ils sont
//     vides. ÉCART : un représentant déjà présent est gardé (celui du client seulement s'il manque), ce qui respecte le
//     représentant imposé de l'utilisateur ; DOS500 le remettait à 0 puis reprenait celui du client ;
//   - journal NEG100E, ligne 0 « C » (création) : quantité, prix, unité, représentant et type du nouveau dossier (DOS500 SPVAL) ;
//   - audit EVE200 « CR » (EVE400).
// =====================================================================
internal static class CreationDossierDb2
{
    public static async Task ZonesDuClientAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string profil, int numero, string cle,
        CancellationToken ct)
    {
        var sop13 = "";
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT SOP13 FROM {b}.AA0007 WHERE RSOC = ?", ct, societe))
            if (await rd.ReadAsync(ct)) sop13 = rd.Texte(0);
        var client = $"FROM {b}.AA0003 c WHERE c.RSOC = a.RSOC AND c.RGEN = a.RGEN AND c.RCLI = a.RCLI";
        string Client(string colonne) => $"(SELECT c.{colonne} {client})";
        await Executer(cnx, tx, $"""
            UPDATE {b}.AB001 a SET
                CCREP = CASE WHEN a.CCREP <> 0 THEN a.CCREP ELSE COALESCE({Client("CREPRE")}, 0) END,
                CCINAT = COALESCE(NULLIF(CASE WHEN CAST(? AS CHAR(1)) IN ('2', '3') THEN (SELECT MIN(i.ACINI) FROM {b}.AI00F i WHERE i.RPRF = ?)
                                              ELSE {Client("CINAT")} END, ' '), a.CCINAT),
                CCRCVD = CASE WHEN a.CCRCVD = ' ' THEN COALESCE({Client("CREVEN")}, ' ') ELSE a.CCRCVD END,
                CCECAL = CASE WHEN a.CCECAL = ' ' THEN COALESCE({Client("CMODTR")}, ' ') ELSE a.CCECAL END
            WHERE a.RSOC = ? AND a.RDOSS = ? AND a.CCDCLE = ?
            """, ct, sop13, profil.ToUpperInvariant(), societe, numero, cle);
        await Executer(cnx, tx, $"""
            UPDATE {b}.AB001 a SET CCTXCO = COALESCE((SELECT c.CTXCO {client} AND c.CTXCO <> 0),
                                                     (SELECT r.ITXCOM FROM {b}.B000F r WHERE r.RSOC = a.RSOC AND r.RREPR = a.CCREP), 0)
            WHERE a.RSOC = ? AND a.RDOSS = ? AND a.CCDCLE = ?
            """, ct, societe, numero, cle);
    }

    public static Task JournalCreationAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string profil, int numero, string cle,
        DateTime maintenant, CancellationToken ct) =>
        Executer(cnx, tx, $"""
            INSERT INTO {b}.NEG100E (RSOC, RDOSS, DNDCLE, DNNLIG, ANCART, ANCND, ANCQTE, ANCPUS, ANCUV, ANCPXC, DNART, DNIND, DNQTEC,
                DNPUS, DNUV, DNPXCE, DEDTMO, DEDTHE, DETYMO, DETRAI, DEPROF, ANCREP, DNREP, ANCTYC, DNTYPC)
            SELECT RSOC, RDOSS, CCDCLE, 0, ' ', ' ', 0, 0, ' ', 0, ' ', ' ', CCQTEC, CCPXVE, CCUNIT, CCPXCE, CAST(? AS NUMERIC(8, 0)),
                   CAST(? AS NUMERIC(6, 0)), 'C', 'N', CAST(? AS CHAR(10)), 0, CCREP, ' ', CCTYPC
            FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?
            """, ct, BaseDb2.AAAAMMJJ(DateOnly.FromDateTime(maintenant)), maintenant.Hour * 10000 + maintenant.Minute * 100 + maintenant.Second,
            profil.ToUpperInvariant(), societe, numero, cle);

    // Audit EVE200 « CR » : n° de ligne MAX + 1, nouvel essai si un autre l'a pris entre-temps
    public static async Task AuditAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string profil, int numero, string cle,
        CancellationToken ct)
    {
        for (var essai = 1; ; essai++)
            try
            {
                await Executer(cnx, tx, $"""
                    INSERT INTO {b}.EVE200 (AMLIG, RSOC, AMTYPE, AMDATE, AMPROF, AMDOSS, AMDCLE)
                    SELECT COALESCE(MAX(AMLIG), 0) + 1, CAST(? AS NUMERIC(4, 0)), 'CR', CURRENT TIMESTAMP, CAST(? AS CHAR(10)),
                           CAST(? AS NUMERIC(5, 0)), CAST(? AS CHAR(1)) FROM {b}.EVE200
                    """, ct, societe, profil.ToUpperInvariant(), numero, cle);
                return;
            }
            catch (OdbcException ex) when (essai < 3 && ex.Message.Contains("SQL0803"))
            {
                // clé en double : n° pris par une autre écriture, on recalcule
            }
    }

    private static async Task Executer(OdbcConnection cnx, OdbcTransaction tx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}

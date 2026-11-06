using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Logistique.Contrats;
using NetPrint.Socle;

namespace NetPrint.Modules.Logistique.Donnees;

// =====================================================================
// En-tête d'un BL modifié seul (EXP009, texte de pied EXP012), commun à tous ses éléments : sous verrou du BL, en une
// transaction, BL relu (éléments de produit fini / négoce, ni facturés ni retournés), port franco réimputé (transporteur,
// barème ou département changés). Ni lignes ni stock : la date d'expédition n'est pas écrite.
// =====================================================================
internal sealed partial class SaisieBlDb2
{
    public async Task<string?> RefusEnteteAsync(int societe, int numero, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await RefusEnteteAsync(cnx, null, societe, numero, ct);
    }

    private async Task<string?> RefusEnteteAsync(OdbcConnection cnx, OdbcTransaction? tx, int societe, int numero, CancellationToken ct)
    {
        const string sql = """
            SELECT COUNT(*),
                   COALESCE(SUM(CASE WHEN e.HBLFAC = 'O' OR e.HNOFAC <> 0 THEN 1 ELSE 0 END), 0),
                   COALESCE(SUM(CASE WHEN e.HETABL <> 'C' OR e.HTYPBL = 1 OR e.HNODOS = 0 THEN 1 ELSE 0 END), 0),
                   (SELECT COUNT(*) FROM {b}.EXP010 r WHERE r.RSOC = ? AND r.HNOBLO = ?)
            FROM {b}.EXP010 e WHERE e.RSOC = ? AND e.HNOBL = ?
            """;
        object?[] valeurs = [societe, numero, societe, numero];
        await using var rd = tx is null ? await Lire(cnx, sql, ct, valeurs) : await Lire(cnx, tx, sql, ct, valeurs);
        await rd.ReadAsync(ct);
        if (rd.Entier(0) == 0) return "BL inexistant.";
        if (rd.Entier(1) > 0) return "Ce BL est facturé : son en-tête ne peut plus être modifié.";
        if (rd.Entier(3) > 0) return "Ce BL a un retour de marchandises : son en-tête ne peut plus être modifié.";
        if (rd.Entier(2) > 0) return "Seuls les BL de produit fini ou de négoce se modifient dans cette version.";
        return null;
    }

    public async Task EnregistrerEnteteAsync(int societe, string profil, SaisieEnteteBl e, bool calculPort, CancellationToken ct)
    {
        profil = profil.ToUpperInvariant();
        await using var cnx = await OuvrirAsync(ct);
        var verrou = CleVerrouBl(societe, e.NumeroBl);
        await PoserVerrouAsync(cnx, "BL", verrou, profil, "Ce BL est en cours de modification par", ct);
        try
        {
            await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var valide = false;
            try
            {
                if (await RefusEnteteAsync(cnx, tx, societe, e.NumeroBl, ct) is { } refus) throw new RegleMetierException(refus);
                await ModifierEnteteAsync(cnx, tx, societe, e.NumeroBl, e, ct, avecDate: false);
                await EcrireTextePiedAsync(cnx, tx, societe, e.NumeroBl, e.TextePied, ct);
                await ImputerPortAsync(cnx, tx, societe, e.NumeroBl, calculPort, ct);
                await tx.CommitAsync(ct);
                valide = true;
            }
            finally
            {
                if (!valide) await tx.RollbackAsync(CancellationToken.None);
            }
        }
        finally
        {
            await LeverVerrouAsync(cnx, "BL", verrou, profil);
        }
        await AuditAsync(cnx, societe, profil, e.NumeroBl, "MO");
    }
}

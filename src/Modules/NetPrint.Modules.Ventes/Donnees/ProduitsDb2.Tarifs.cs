using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Écritures des tarifs quantités MOD090E / MOD090D (FEN_TarifQte, suppression de FEN_SaisieProduit) : en-tête et tranches dans
// une seule transaction (le WinDev enchaînait les requêtes sans transaction). Les tranches sont supprimées puis réécrites (R9).
// La suppression prend la date numérique pour les tranches comme pour l'en-tête (le WinDev passait une date texte, A3).
// La fiche produit MOD010 est verrouillée pendant la transaction (écritures d'un même produit l'une après l'autre, pas de
// clôture en cours de route) ; en modification, les lignes MOD090E et MOD090D du tarif le sont aussi (le programme 5250 MOD025
// met à jour les tranches sans passer par la fiche ni par l'en-tête).
// =====================================================================
internal sealed partial class ProduitsDb2
{
    public enum ResultatTarif { Fait, ProduitCloture, Existe, Modifie }

    public async Task<OrigineTarifProduit?> LireTarifAsync(int societe, int produit, CleTarifProduit cle, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await LireTarifAsync(cnx, null, societe, produit, cle, ct);
    }

    private async Task<OrigineTarifProduit?> LireTarifAsync(OdbcConnection cnx, OdbcTransaction? tx, int societe, int produit, CleTarifProduit cle,
        CancellationToken ct)
    {
        object?[] valeurs = [societe, produit, cle.CompteGeneral, cle.CompteClient, cle.Date];
        const string where = "RSOC = ? AND CMOD = ? AND CGEN = ? AND CCLI = ? AND CDATEA = ?";
        string commentaire, prorata;
        await using (var cmd = Commande(cnx, tx, $"SELECT CCOMM, CPRORAT FROM {Bib}.MOD090E WHERE {where}", valeurs))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await rd.ReadAsync(ct)) return null;
            (commentaire, prorata) = (rd.GetString(0).TrimEnd(), rd.GetString(1));
        }
        var tranches = new List<TrancheEnregistree>();
        await using (var cmd = Commande(cnx, tx,
            $"SELECT CQTMN, CQTMX, CPRXVT, CPRXRV, CUNITE, CDEVIS, CVERS, CHYPO FROM {Bib}.MOD090D WHERE {where}", valeurs))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                tranches.Add(new(rd.Entier(0), rd.Entier(1), rd.Nombre(2), rd.Nombre(3), rd.Texte(4), rd.Entier(5), rd.Entier(6), rd.Entier(7)));
        return new(cle, commentaire, prorata, Trier(tranches));
    }

    // Ordre stable de comparaison des tranches lues et saisies
    internal static IReadOnlyList<TrancheEnregistree> Trier(IEnumerable<TrancheEnregistree> tranches) =>
        [.. tranches.OrderBy(t => t.Minimum).ThenBy(t => t.Maximum).ThenBy(t => t.PrixVente).ThenBy(t => t.PrixRevient)
            .ThenBy(t => t.Unite, StringComparer.Ordinal).ThenBy(t => t.Devis).ThenBy(t => t.Version).ThenBy(t => t.Hypothese)];

    // Unités de vente AA00083 'UV' utilisables dans MOD090D.CUNITE (CHAR(2)) ; libellé de la 1ʳᵉ langue
    public async Task<IReadOnlyList<(string Code, string Libelle)>> UnitesTarifAsync(int societe, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await UnitesTarifAsync(cnx, societe, ct);
    }

    private async Task<IReadOnlyList<(string Code, string Libelle)>> UnitesTarifAsync(OdbcConnection cnx, int societe, CancellationToken ct)
    {
        await using var cmd = Commande(cnx, $"""
            SELECT RARG, MIN(TLIB1) FROM {Bib}.AA00083 WHERE RSOC = ? AND RTABLE = 'UV' AND TTAG <> '*' AND RARG NOT IN ('.', '..')
            AND LENGTH(RTRIM(RARG)) <= 2 GROUP BY RARG
            """, [societe]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var unites = new List<(string, string)>();
        while (await rd.ReadAsync(ct)) unites.Add((rd.Texte(0), rd.Texte(1)));
        return [.. unites.Where(u => u.Item1 != "").OrderBy(u => u.Item1, StringComparer.Ordinal)];
    }

    // Client (en création et en copie), unités et devis des tranches nouvelles ou changées ; premier message d'erreur, ou null
    public async Task<string?> ControlerReferencesTarifAsync(int societe, CleTarifProduit cle, bool controlerClient,
        IReadOnlyList<TrancheEnregistree> tranches, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        async Task<bool> Existe(string sql, params object?[] valeurs)
        {
            await using var cmd = Commande(cnx, sql, valeurs);
            return await cmd.ExecuteScalarAsync(ct) is not null;
        }
        if (controlerClient && cle.CompteClient != 0
            && !await Existe($"SELECT 1 FROM {b}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ? AND CTAG <> '*'", societe, cle.CompteGeneral, cle.CompteClient))
            return "Le client n'existe pas.";
        if (tranches.Count > 0)
        {
            var connues = (await UnitesTarifAsync(cnx, societe, ct)).Select(u => u.Code).ToHashSet();
            if (tranches.Select(t => t.Unite).FirstOrDefault(u => !connues.Contains(u)) is { } inconnue) return $"L'unité {inconnue} n'existe pas.";
        }
        foreach (var (devis, version, hypothese) in tranches.Where(t => t.Devis != 0).Select(t => (t.Devis, t.Version, t.Hypothese)).Distinct())
            if (!await Existe($"SELECT 1 FROM {b}.D5000F WHERE RSOC = ? AND RDEV = ? AND RVERS = ? AND RHYPO = ? FETCH FIRST 1 ROW ONLY",
                    societe, devis, version, hypothese))
                return $"Le devis {devis:00000} v{version} h{hypothese} n'existe pas.";
        return null;
    }

    public async Task<ResultatTarif> CreerTarifAsync(int societe, int produit, CleTarifProduit cle, string commentaire, bool prorata,
        IReadOnlyList<TrancheEnregistree> tranches, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        return (await EnTransactionAsync(cnx, async tx =>
        {
            if (!await ProduitActifAsync(cnx, tx, societe, produit, ct)) return ResultatTarif.ProduitCloture;
            if (await LireTarifAsync(cnx, tx, societe, produit, cle, ct) is not null) return ResultatTarif.Existe;
            await Executer(cnx, tx, $"INSERT INTO {Bib}.MOD090E (RSOC, CMOD, CGEN, CCLI, CDATEA, CCOMM, CPRORAT) VALUES (?, ?, ?, ?, ?, ?, ?)", ct,
                societe, produit, cle.CompteGeneral, cle.CompteClient, cle.Date, commentaire, prorata ? "O" : "N");
            await EcrireTranchesAsync(cnx, tx, societe, produit, cle, tranches, ct);
            return ResultatTarif.Fait;
        }, ct))!.Value;
    }

    // Modifie : le tarif a été modifié ou supprimé par un autre poste depuis la lecture de l'origine
    public async Task<ResultatTarif> ModifierTarifAsync(int societe, int produit, OrigineTarifProduit origine, string commentaire, bool prorata,
        IReadOnlyList<TrancheEnregistree> tranches, CancellationToken ct)
    {
        var cle = origine.Cle;
        await using var cnx = await OuvrirAsync(ct);
        return (await EnTransactionAsync(cnx, async tx =>
        {
            if (!await ProduitActifAsync(cnx, tx, societe, produit, ct)) return ResultatTarif.ProduitCloture;
            // L'en-tête est réécrit même inchangé : sa ligne reste verrouillée jusqu'à la fin de la transaction
            var n = await Executer(cnx, tx, $"""
                UPDATE {Bib}.MOD090E SET CCOMM = ?, CPRORAT = ?
                WHERE RSOC = ? AND CMOD = ? AND CGEN = ? AND CCLI = ? AND CDATEA = ? AND CCOMM = ? AND CPRORAT = ?
                """, ct, commentaire, prorata ? "O" : "N", societe, produit, cle.CompteGeneral, cle.CompteClient, cle.Date, origine.Commentaire, origine.Prorata);
            if (n != 1) return ResultatTarif.Modifie;
            // Tranches verrouillées avant d'être relues et comparées à celles lues à l'ouverture
            await Executer(cnx, tx, $"UPDATE {Bib}.MOD090D SET CQTMN = CQTMN WHERE RSOC = ? AND CMOD = ? AND CGEN = ? AND CCLI = ? AND CDATEA = ?", ct,
                societe, produit, cle.CompteGeneral, cle.CompteClient, cle.Date);
            var lues = await LireTarifAsync(cnx, tx, societe, produit, cle, ct);
            if (lues is null || !lues.Tranches.SequenceEqual(origine.Tranches)) return ResultatTarif.Modifie;
            await Executer(cnx, tx, $"DELETE FROM {Bib}.MOD090D WHERE RSOC = ? AND CMOD = ? AND CGEN = ? AND CCLI = ? AND CDATEA = ?", ct,
                societe, produit, cle.CompteGeneral, cle.CompteClient, cle.Date);
            await EcrireTranchesAsync(cnx, tx, societe, produit, cle, tranches, ct);
            return ResultatTarif.Fait;
        }, ct))!.Value;
    }

    // null : le tarif n'existe plus
    public async Task<ResultatTarif?> SupprimerTarifAsync(int societe, int produit, CleTarifProduit cle, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await EnTransactionAsync(cnx, async tx =>
        {
            if (!await ProduitActifAsync(cnx, tx, societe, produit, ct)) return ResultatTarif.ProduitCloture;
            object?[] valeurs = [societe, produit, cle.CompteGeneral, cle.CompteClient, cle.Date];
            const string where = "RSOC = ? AND CMOD = ? AND CGEN = ? AND CCLI = ? AND CDATEA = ?";
            if (await Executer(cnx, tx, $"DELETE FROM {Bib}.MOD090E WHERE {where}", ct, valeurs) != 1) return null;
            await Executer(cnx, tx, $"DELETE FROM {Bib}.MOD090D WHERE {where}", ct, valeurs);
            return ResultatTarif.Fait;
        }, ct);
    }

    private async Task EcrireTranchesAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, int produit, CleTarifProduit cle,
        IReadOnlyList<TrancheEnregistree> tranches, CancellationToken ct)
    {
        foreach (var t in tranches)
            await Executer(cnx, tx, $"""
                INSERT INTO {Bib}.MOD090D (RSOC, CMOD, CDATEA, CQTMN, CQTMX, CPRXVT, CPRXRV, CUNITE, CDEVIS, CVERS, CHYPO, CGEN, CCLI)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
                """, ct, societe, produit, cle.Date, t.Minimum, t.Maximum, t.PrixVente, t.PrixRevient, t.Unite, t.Devis, t.Version, t.Hypothese,
                cle.CompteGeneral, cle.CompteClient);
    }

    // Produit non clôturé, dont la ligne reste verrouillée jusqu'à la fin de la transaction
    private async Task<bool> ProduitActifAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, int produit, CancellationToken ct) =>
        await Executer(cnx, tx, $"UPDATE {Bib}.MOD010 SET MTAG = MTAG WHERE RSOC = ? AND RMODEL = ? AND MTAG <> '*'", ct, societe, produit) == 1;

    // Validée seulement si le travail renvoie Fait ; annulée sinon (refus métier, exception)
    private static async Task<ResultatTarif?> EnTransactionAsync(OdbcConnection cnx, Func<OdbcTransaction, Task<ResultatTarif?>> travail, CancellationToken ct)
    {
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var validee = false;
        try
        {
            var resultat = await travail(tx);
            if (resultat == ResultatTarif.Fait) { await tx.CommitAsync(ct); validee = true; }
            return resultat;
        }
        finally
        {
            if (!validee) await tx.RollbackAsync(CancellationToken.None);
        }
    }

    private static async Task<int> Executer(OdbcConnection cnx, OdbcTransaction tx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = Commande(cnx, tx, sql, valeurs);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private static OdbcCommand Commande(OdbcConnection cnx, OdbcTransaction? tx, string sql, object?[] valeurs)
    {
        var cmd = Commande(cnx, sql, valeurs);
        cmd.Transaction = tx;
        return cmd;
    }
}

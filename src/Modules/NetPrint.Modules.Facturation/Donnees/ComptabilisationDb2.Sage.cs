using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Facturation.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Facturation.Donnees;

// =====================================================================
// Comptabilité Sage (PTYPEC 10, FAC216) : références du fichier d'import (FichierSage) et marque des factures comptabilisées.
// Le fichier est remis à l'utilisateur (téléchargement) au lieu d'être déposé dans /Home/NetPrint/SAGE de l'IBM i. Marque en une
// transaction, sous le même verrou PRTLCK « COMPTA » que le sas ; regénération : factures déjà comptabilisées, rien n'est changé
// (le fichier est seulement refait).
// =====================================================================
internal sealed partial class ComptabilisationDb2
{
    public async Task<(ReferencesSage References, string NomCourt)> ReferencesSageAsync(int societe, IReadOnlyList<PieceAEcrire> pieces,
        CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);

        var tiers = new Dictionary<CompteComptable, string>();
        var clients = pieces.SelectMany(p => p.Piece.Ecritures).Select(e => e.Compte)
            .Where(FichierSage.CompteClient).Distinct().ToList();
        foreach (var paquet in clients.Chunk(100))
        {
            await using var rd = await Lecteur.ExecuterAsync(cnx, $"""
                SELECT RGEN, RCLI, CTIERS, CTELEX FROM {Bib}.AA0003
                WHERE RSOC = ? AND ({string.Join(" OR ", paquet.Select(_ => "(RGEN = ? AND RCLI = ?)"))})
                """, ct, [societe, .. paquet.SelectMany(c => new object[] { c.General, c.Auxiliaire })]);
            while (await rd.ReadAsync(ct))
                tiers[new CompteComptable(rd.Entier(0), rd.Entier(1))] = rd.Texte(2).Trim() is { Length: > 0 } t ? t : rd.Texte(3).Trim();
        }

        var representants = new Dictionary<int, string>();
        var reps = pieces.Select(p => p.Facture.Representant).Where(r => r != 0).Distinct().ToList();
        foreach (var paquet in reps.Chunk(100))
        {
            await using var rd = await Lecteur.ExecuterAsync(cnx,
                $"SELECT RREPR, INOM FROM {Bib}.B000F WHERE RSOC = ? AND RREPR IN ({string.Join(", ", paquet.Select(_ => "?"))})",
                ct, [societe, .. paquet.Cast<object>()]);
            while (await rd.ReadAsync(ct)) representants.TryAdd(rd.Entier(0), rd.Texte(1).Trim());
        }

        var taxes = new Dictionary<string, string>();
        await using (var rd = await Lecteur.ExecuterAsync(cnx, $"SELECT TVA02, TVA03 FROM {Bib}.FCTVA WHERE TVA01 = ?", ct, societe))
            while (await rd.ReadAsync(ct)) taxes[rd.Texte(0).Trim()] = rd.Texte(1).Trim();

        var reglements = new Dictionary<string, int>();
        await using (var rd = await Lecteur.ExecuterAsync(cnx, $"SELECT RQ002, RQ003 FROM {Bib}.FRGEQU WHERE RQ001 = ?", ct, societe))
            while (await rd.ReadAsync(ct)) reglements[rd.Texte(0).Trim()] = rd.Entier(1);

        var taux = new Dictionary<string, TauxTvaDate>();
        await using (var rd = await Lecteur.ExecuterAsync(cnx, $"SELECT CTVA, CTXTVA, CTTVA2, CTDAT2 FROM {Bib}.FAC025 WHERE RSOC = ?", ct, societe))
            while (await rd.ReadAsync(ct)) taux.TryAdd(rd.Texte(0).Trim(), new TauxTvaDate(rd.Nombre(1), rd.Nombre(2), rd.Entier(3)));

        var nomCourt = "";
        await using (var rd = await Lecteur.ExecuterAsync(cnx, $"SELECT SNOMC FROM {Bib}.AA0007 WHERE RSOC = ?", ct, societe))
            if (await rd.ReadAsync(ct)) nomCourt = rd.Texte(0).Trim();

        return (new ReferencesSage(tiers, representants, taxes, reglements, taux), nomCourt);
    }

    // Fichier des clients Sage 500 (FAC217CLI) : comptes des écritures dont la fiche AA0003 a un n° de tiers Sage (CTIERS ou CTELEX),
    // dans l'ordre des comptes
    public async Task<IReadOnlyList<ClientSage500>> ClientsSage500Async(int societe, IReadOnlyList<PieceAEcrire> pieces, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        var comptes = pieces.SelectMany(p => p.Piece.Ecritures).Select(e => e.Compte).Distinct()
            .OrderBy(c => c.General).ThenBy(c => c.Auxiliaire).ToList();
        var clients = new List<ClientSage500>();
        foreach (var paquet in comptes.Chunk(100))
        {
            await using var rd = await Lecteur.ExecuterAsync(cnx, $"""
                SELECT c.RGEN, c.RCLI, c.CTIERS, c.CTELEX, c.CNOM, c.CFJ, c.ICAPE, c.CRFEXP, c.CSIREN, c.CSIRET, c.CPAYS,
                       COALESCE((SELECT MAX(t.TLIB1) FROM {Bib}.AA00081 t WHERE t.RSOC = c.RSOC AND t.RTABLE = 'PY' AND t.RARG = c.CPAYS), ''),
                       c.CRUE1, c.CRUE2, c.CPOSTA, c.CVILLE, c.CTELEP, c.CTELEC, c.CEMAIL, c.CBANQ, c.CGUICH, c.CNOCPT, c.CRIB, c.CDESIG,
                       c.CMODE, (SELECT MAX(q.RQ003) FROM {Bib}.FRGEQU q WHERE q.RQ001 = c.RSOC AND q.RQ002 = c.CMODE),
                       c.CREPRE, COALESCE((SELECT MAX(r.INOM) FROM {Bib}.B000F r WHERE r.RSOC = c.RSOC AND r.RREPR = c.CREPRE), ''), c.CSFAFC
                FROM {Bib}.AA0003 c
                WHERE c.RSOC = ? AND (c.CTIERS <> '' OR c.CTELEX <> '')
                  AND ({string.Join(" OR ", paquet.Select(_ => "(c.RGEN = ? AND c.RCLI = ?)"))})
                """, ct, [societe, .. paquet.SelectMany(c => new object[] { c.General, c.Auxiliaire })]);
            while (await rd.ReadAsync(ct))
                clients.Add(new ClientSage500(new CompteComptable(rd.Entier(0), rd.Entier(1)), rd.Texte(2), rd.Texte(3), rd.Texte(4), rd.Texte(5),
                    rd.Texte(6), rd.Texte(7), rd.Texte(8), rd.Texte(9), rd.Texte(10), rd.Texte(11), rd.Texte(12), rd.Texte(13), rd.Texte(14),
                    rd.Texte(15), rd.Texte(16), rd.Texte(17), rd.Texte(18), rd.Entier(19), rd.Entier(20), rd.Texte(21), rd.Entier(22),
                    rd.Texte(23), rd.Texte(24), rd.Texte(25) is { Length: > 0 } rq ? int.Parse(rq, System.Globalization.CultureInfo.InvariantCulture) : null, rd.Entier(26), rd.Texte(27), rd.Nombre(28)));
        }
        return [.. clients.OrderBy(c => c.Compte.General).ThenBy(c => c.Compte.Auxiliaire)];
    }

    public async Task MarquerComptabiliseesAsync(int societe, IReadOnlyList<PieceAEcrire> pieces, bool regeneration, DateTime maintenant,
        CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var executer = Executeur(cnx, tx, ct);
        var valide = false;
        try
        {
            var societesComptables = await VerrouillerAsync(executer, pieces);
            foreach (var paquet in pieces.Chunk(Paquet))
                await MarquerAsync(executer, societe, paquet, regeneration, DateOnly.FromDateTime(maintenant));
            await DeverrouillerAsync(executer, societesComptables);
            await tx.CommitAsync(ct);
            valide = true;
        }
        finally
        {
            if (!valide) try { await tx.RollbackAsync(CancellationToken.None); } catch (OdbcException) { }
        }
    }
}

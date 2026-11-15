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

        var nomCourt = "";
        await using (var rd = await Lecteur.ExecuterAsync(cnx, $"SELECT SNOMC FROM {Bib}.AA0007 WHERE RSOC = ?", ct, societe))
            if (await rd.ReadAsync(ct)) nomCourt = rd.Texte(0).Trim();

        return (new ReferencesSage(tiers, representants, taxes, reglements), nomCourt);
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

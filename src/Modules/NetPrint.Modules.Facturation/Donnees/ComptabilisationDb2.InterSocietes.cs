using NetPrint.Modules.Facturation.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Facturation.Donnees;

// Paramètres inter-sociétés de la société vendeuse (FAC450) : FACCI1 des clients des factures, FACCI2 de leurs sociétés acheteuses,
// raison sociale AA0007.SRS ; lus seulement si un client des factures est déclaré dans FACCI1
internal sealed partial class ComptabilisationDb2
{
    public async Task<ParametresInterSocietes> InterSocietesAsync(int societe, IEnumerable<CompteComptable> clients, CancellationToken ct)
    {
        var comptes = clients.Distinct().ToList();
        if (comptes.Count == 0) return ParametresInterSocietes.Aucun;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);

        var trouves = new Dictionary<CompteComptable, ClientInterSocietes>();
        foreach (var paquet in comptes.Chunk(100))
        {
            await using var rd = await Lecteur.ExecuterAsync(cnx, $"""
                SELECT FGENC, FAUXC, SOCQA, FGENF, FAUXF, FJALA, FMODE, FEMAIL1, FEMAIL2 FROM {Bib}.FACCI1
                WHERE SOCQV = ? AND ({string.Join(" OR ", paquet.Select(_ => "(FGENC = ? AND FAUXC = ?)"))})
                ORDER BY SOCQA
                """, ct, [societe, .. paquet.SelectMany(c => new object[] { c.General, c.Auxiliaire })]);
            while (await rd.ReadAsync(ct))
                trouves.TryAdd(new CompteComptable(rd.Entier(0), rd.Entier(1)), new ClientInterSocietes(rd.Entier(2),
                    new CompteComptable(rd.Entier(3), rd.Entier(4)), rd.Texte(5).Trim(), rd.Texte(6).Trim(), rd.Texte(7).Trim(), rd.Texte(8).Trim()));
        }
        if (trouves.Count == 0) return ParametresInterSocietes.Aucun;

        var charges = new Dictionary<(CompteComptable, int), CompteComptable>();
        var acheteuses = trouves.Values.Select(c => c.SocieteAcheteuse).Distinct().ToList();
        await using (var rd = await Lecteur.ExecuterAsync(cnx, $"""
            SELECT FGENPR, FAUXPR, SOCQA, FGENCH, FAUXCH FROM {Bib}.FACCI2
            WHERE SOCQV = ? AND SOCQA IN ({string.Join(", ", acheteuses.Select(_ => "?"))})
            """, ct, [societe, .. acheteuses.Cast<object>()]))
            while (await rd.ReadAsync(ct))
                charges.TryAdd((new CompteComptable(rd.Entier(0), rd.Entier(1)), rd.Entier(2)), new CompteComptable(rd.Entier(3), rd.Entier(4)));

        var raison = "";
        await using (var rd = await Lecteur.ExecuterAsync(cnx, $"SELECT SRS FROM {Bib}.AA0007 WHERE RSOC = ?", ct, societe))
            if (await rd.ReadAsync(ct)) raison = rd.Texte(0).Trim();
        return new ParametresInterSocietes(trouves, charges, raison);
    }
}

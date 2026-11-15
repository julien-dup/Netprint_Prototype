using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Destinataires des e-mails internes d'un événement de dossier (TRTMSG) : AB001 (désignation, fabricant, représentant), AA0003
// (client), AI00F (profils, e-mails ACMEL comme TRTMSG, sinon ACMELE), B000F (représentant), DOS030 (paramètres du type d'événement)
internal sealed class MessagesEvenementsDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    internal sealed record Contexte(string Designation, string Client, string Expediteur, Destinataire? Fabricant, Destinataire? Representant);

    public async Task<Contexte?> ContexteAsync(int societe, string profil, int numero, string cle, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT TRIM(a.CCDES1), COALESCE(TRIM(k.CNOM), ''),
                   COALESCE((SELECT COALESCE(NULLIF(TRIM(u.ACMEL), ''), TRIM(u.ACMELE)) FROM {b}.AI00F u WHERE u.RPRF = ? FETCH FIRST 1 ROW ONLY), ''),
                   COALESCE(TRIM(f.RPRF), ''), COALESCE(TRIM(f.ACNOM), ''), COALESCE(NULLIF(TRIM(f.ACMEL), ''), TRIM(f.ACMELE), ''),
                   COALESCE(TRIM(r.IPROF), ''), COALESCE(TRIM(r.INOM), ''), COALESCE(TRIM(r.IEMAIL), ''),
                   COALESCE((SELECT COALESCE(NULLIF(TRIM(p.ACMEL), ''), TRIM(p.ACMELE)) FROM {b}.AI00F p WHERE p.RPRF = r.IPROF AND r.IPROF <> ' ' FETCH FIRST 1 ROW ONLY), ''),
                   COALESCE((SELECT TRIM(p.ACNOM) FROM {b}.AI00F p WHERE p.RPRF = r.IPROF AND r.IPROF <> ' ' FETCH FIRST 1 ROW ONLY), '')
            FROM {b}.AB001 a
            LEFT OUTER JOIN {b}.AA0003 k ON k.RSOC = a.RSOC AND k.RGEN = a.RGEN AND k.RCLI = a.RCLI
            LEFT OUTER JOIN {b}.AI00F f ON a.CCINAT <> ' ' AND f.RPRF = (SELECT MIN(i.RPRF) FROM {b}.AI00F i WHERE i.ACINI = a.CCINAT)
            LEFT OUTER JOIN {b}.B000F r ON r.RSOC = a.RSOC AND r.RREPR = a.CCREP AND a.CCREP <> 0
            WHERE a.RSOC = ? AND a.RDOSS = ? AND a.CCDCLE = ?
            FETCH FIRST 1 ROW ONLY
            """, ct, profil.ToUpperInvariant(), societe, numero, cle);
        if (!await rd.ReadAsync(ct)) return null;
        var fabricant = rd.Texte(3) == "" ? null : new Destinataire(rd.Texte(3), rd.Texte(4), rd.Texte(5));
        // Représentant : e-mail de son profil s'il en a un (IPROF) et qu'il est renseigné, sinon celui de sa fiche ;
        // fabricant : premier profil des initiales du dossier (ACINI n'est pas unique)
        var representant = rd.Texte(6) != ""
            ? new Destinataire(rd.Texte(6), rd.Texte(10) == "" ? rd.Texte(7) : rd.Texte(10), rd.Texte(9) == "" ? rd.Texte(8) : rd.Texte(9))
            : rd.Texte(8) == "" ? null : new Destinataire("", rd.Texte(7), rd.Texte(8));
        return new Contexte(rd.Texte(0), rd.Texte(1), rd.Texte(2), fabricant, representant);
    }

    public async Task<ParametresMessage?> ParametresAsync(int societe, string type, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT TEEMFA, TEEMRP, TEEMPR, TEPRF1, TEPRF2, TEPRF3, TEPRF4, TEPRF5, TRIM(TELIB) FROM {Bib}.DOS030 WHERE RSOC = ? AND TETYPE = ?
            """, ct, societe, type);
        return await rd.ReadAsync(ct)
            ? new ParametresMessage(rd.Texte(0) == "O", rd.Texte(1) == "O", rd.Texte(2) == "O", [.. Enumerable.Range(3, 5).Select(rd.Texte)], rd.Texte(8))
            : null;
    }

    public async Task<IReadOnlyDictionary<string, Destinataire>> ProfilsAsync(IReadOnlyList<string> profils, CancellationToken ct)
    {
        var resultat = new Dictionary<string, Destinataire>();
        var codes = profils.Where(p => p != "").Distinct().ToList();
        if (codes.Count == 0) return resultat;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var rd = await Db2Production.Lire(cnx, null,
            $"SELECT TRIM(RPRF), TRIM(ACNOM), COALESCE(NULLIF(TRIM(ACMEL), ''), TRIM(ACMELE)) FROM {Bib}.AI00F WHERE RPRF IN ({string.Join(", ", codes.Select(_ => "?"))})", ct, [.. codes]);
        while (await rd.ReadAsync(ct)) resultat.TryAdd(rd.Texte(0), new Destinataire(rd.Texte(0), rd.Texte(1), rd.Texte(2)));
        return resultat;
    }
}

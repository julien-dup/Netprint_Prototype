using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Documents d'un tiers : PRT059F (RGEN / RCLI d'un client, RPROSP d'un prospect ; ID identité ; CPFILE BLOB 7 Mo),
// requêtes de FEN_Documents (ConsultationClients) en SQL paramétré. Pas de transaction (une seule instruction).
// =====================================================================
internal sealed class DocumentsTiersDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    // Comme FEN_Documents : un client par RGEN / RCLI, un prospect par RPROSP (sans compte : un document d'un client peut
    // garder le n° du prospect d'origine)
    private static (string Sql, object?[] Valeurs) Filtre(CleTiers t) =>
        t.EstProspect ? ("RPROSP = ? AND RGEN = 0", [t.Prospect]) : ("RGEN = ? AND RCLI = ?", [t.CompteGeneral, t.CompteClient]);

    // Les plus récents d'abord ; au plus Maximum (une ligne de plus lue pour savoir si la liste est coupée)
    public async Task<ResultatRecherche<DocumentTiers>> LireAsync(int societe, CleTiers tiers, CancellationToken ct)
    {
        var (filtre, valeurs) = Filtre(tiers);
        var max = LimitesRecherche.Maximum;
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx,
            $"SELECT ID, CPDNOM, CPDATE FROM {Bib}.PRT059F WHERE RSOC = ? AND {filtre} ORDER BY CPDATE DESC, ID DESC FETCH FIRST {max + 1} ROWS ONLY",
            [societe, .. valeurs]);
        var documents = new List<DocumentTiers>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
            documents.Add(new(rd.Entier(0), rd.Texte(1), rd.IsDBNull(2) ? null : Convert.ToDateTime(rd.GetValue(2))));
        var tronque = documents.Count > max;
        return new(tronque ? documents[..max] : documents, tronque);
    }

    // Identifiant et date relus dans la même instruction (le WinDev relisait « select max(id) », faux si deux postes ajoutent ensemble)
    public async Task<DocumentTiers> AjouterAsync(int societe, CleTiers tiers, string nom, string extension, byte[] contenu, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"""
            SELECT ID, CPDATE FROM FINAL TABLE (
                INSERT INTO {Bib}.PRT059F (RSOC, RGEN, RCLI, RPROSP, CPDNOM, CPDEXT, CPFILE, CPDATE, CPCOMM)
                VALUES (?, ?, ?, ?, ?, ?, ?, CURRENT_TIMESTAMP, ''))
            """;
        foreach (var v in new object[] { societe, tiers.CompteGeneral, tiers.CompteClient, tiers.Prospect, nom, extension }) cmd.Parameters.Valeur(v);
        cmd.Parameters.Binaire(contenu);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        await rd.ReadAsync(ct);
        return new(rd.Entier(0), nom, rd.IsDBNull(1) ? null : Convert.ToDateTime(rd.GetValue(1)));
    }

    public async Task SupprimerAsync(int societe, CleTiers tiers, int id, CancellationToken ct)
    {
        var (filtre, valeurs) = Filtre(tiers);
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"DELETE FROM {Bib}.PRT059F WHERE RSOC = ? AND ID = ? AND {filtre}", [societe, id, .. valeurs]);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<(CleTiers Tiers, string Nom, byte[] Contenu)?> LireFichierAsync(int societe, int id, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"SELECT RGEN, RCLI, RPROSP, CPDNOM, CPFILE FROM {Bib}.PRT059F WHERE RSOC = ? AND ID = ?", [societe, id]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;
        // Document d'un client s'il porte un compte (même s'il garde le n° du prospect d'origine), sinon d'un prospect
        var tiers = rd.Entier(0) != 0 ? CleTiers.Client(rd.Entier(0), rd.Entier(1)) : CleTiers.DuProspect(rd.Entier(2));
        return (tiers, rd.Texte(3), rd.IsDBNull(4) ? [] : (byte[])rd.GetValue(4));
    }

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return cnx;
    }

    private static OdbcCommand Commande(OdbcConnection cnx, string sql, object?[] valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return cmd;
    }
}

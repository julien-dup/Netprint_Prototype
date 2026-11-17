using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Paramétrage des offres (lot O5) : modèles OFR210 et textes types OFR220.
// Les documents sont lus par morceaux en hexadécimal (OffresDb2.LireFichierAsync) : le pilote IBM i Access de la VM
// de recette échoue sur toute colonne binaire lue d'un coup.
// =====================================================================
internal sealed class ParametrageOffresDb2(IConfiguration config, OffresDb2 offres)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    // ---------- Modèles (OFR210) ----------
    public async Task<List<ModeleOffre>> ListerModelesAsync(int societe, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT OMTYPD, RCAT, RSCAT, OMCHAP, OMLANG, OMPRES, OMORIG, OMDMOD, OMPMOD, LENGTH(OMFICH)
            FROM {Bib}.OFR210 WHERE RSOC = ?
            ORDER BY OMTYPD, RCAT, RSCAT, OMCHAP, OMLANG
            """, societe);
        var modeles = new List<ModeleOffre>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
            modeles.Add(new ModeleOffre(
                new CleModeleOffre(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Texte(4).Trim() == "1" ? "en" : "fr"),
                rd.Texte(5), rd.Texte(6), rd.GetDateTime(7), rd.Texte(8), rd.Entier(9)));
        return modeles;
    }

    public async Task<byte[]?> LireModeleAsync(int societe, CleModeleOffre cle, string langueBrute, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await offres.LireFichierAsync(cnx, "OFR210", "OMFICH",
            "RSOC = ? AND OMTYPD = ? AND RCAT = ? AND RSCAT = ? AND OMCHAP = ? AND OMLANG = ?", ct,
            societe, Blanc(cle.TypeProduit), Blanc(cle.Categorie), Blanc(cle.SousCategorie), cle.Chapitre, langueBrute);
    }

    public async Task<bool> ModeleExisteAsync(int societe, CleModeleOffre cle, string langueBrute, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT COUNT(*) FROM {Bib}.OFR210
            WHERE RSOC = ? AND OMTYPD = ? AND RCAT = ? AND RSCAT = ? AND OMCHAP = ? AND OMLANG = ?
            """, societe, Blanc(cle.TypeProduit), Blanc(cle.Categorie), Blanc(cle.SousCategorie), cle.Chapitre, langueBrute);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct)) > 0;
    }

    public async Task EcrireModeleAsync(int societe, CleModeleOffre cle, string langueBrute, string presentation, byte[] docx,
        string profil, CancellationToken ct)
    {
        const string ou = "RSOC = ? AND OMTYPD = ? AND RCAT = ? AND RSCAT = ? AND OMCHAP = ? AND OMLANG = ?";
        object?[] identite = [societe, Blanc(cle.TypeProduit), Blanc(cle.Categorie), Blanc(cle.SousCategorie), cle.Chapitre, langueBrute];
        await using var cnx = await OuvrirAsync(ct);
        var existe = await ModeleExisteAsync(societe, cle, langueBrute, ct);
        await using var cmd = cnx.CreateCommand();
        if (existe)
        {
            cmd.CommandText = $"""
                UPDATE {Bib}.OFR210 SET OMFICH = ?, OMPRES = ?, OMORIG = 'S', OMDMOD = CURRENT TIMESTAMP, OMPMOD = ? WHERE {ou}
                """;
            cmd.Parameters.Binaire(docx);
            cmd.Parameters.Valeur(Blanc(presentation));
            cmd.Parameters.Valeur(profil);
            foreach (var v in identite) cmd.Parameters.Valeur(v);
        }
        else
        {
            cmd.CommandText = $"""
                INSERT INTO {Bib}.OFR210 (RSOC, OMTYPD, RCAT, RSCAT, OMCHAP, OMLANG, OMPRES, OMFICH, OMORIG, OMPMOD)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, 'S', ?)
                """;
            foreach (var v in identite) cmd.Parameters.Valeur(v);
            cmd.Parameters.Valeur(Blanc(presentation));
            cmd.Parameters.Binaire(docx);
            cmd.Parameters.Valeur(profil);
        }
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SupprimerModeleAsync(int societe, CleModeleOffre cle, string langueBrute, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            DELETE FROM {Bib}.OFR210
            WHERE RSOC = ? AND OMTYPD = ? AND RCAT = ? AND RSCAT = ? AND OMCHAP = ? AND OMLANG = ?
            """, societe, Blanc(cle.TypeProduit), Blanc(cle.Categorie), Blanc(cle.SousCategorie), cle.Chapitre, langueBrute);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // ---------- Textes types (OFR220, commune à toutes les sociétés comme OFRTXT) ----------
    public async Task<List<TexteType>> ListerTextesTypesAsync(string profil, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT OTID, OTDESI, OTPROF, OTORIG, OTDMOD, OTPMOD, LENGTH(OTFICH) FROM {Bib}.OFR220
            WHERE OTPROF = ' ' OR OTPROF = ? ORDER BY OTPROF, OTDESI
            """, profil);
        var textes = new List<TexteType>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
        {
            var proprietaire = rd.Texte(2);
            textes.Add(new TexteType(rd.Entier(0), rd.Texte(1), proprietaire != "", proprietaire, rd.Texte(3),
                rd.GetDateTime(4), rd.Texte(5), rd.Entier(6)));
        }
        return textes;
    }

    public async Task<byte[]?> LireTexteTypeAsync(int id, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await offres.LireFichierAsync(cnx, "OFR220", "OTFICH", "OTID = ?", ct, id);
    }

    // Désignation et profil d'un texte type ; null s'il n'existe plus
    public async Task<(string Designation, string Profil)?> LireTexteTypeInfoAsync(int id, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"SELECT OTDESI, OTPROF FROM {Bib}.OFR220 WHERE OTID = ?", id);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        return await rd.ReadAsync(ct) ? (rd.Texte(0), rd.Texte(1)) : null;
    }

    public async Task<int> CreerTexteTypeAsync(string designation, string profil, byte[] docx, string auteur, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using (var cmd = cnx.CreateCommand())
        {
            cmd.CommandText = $"""
                INSERT INTO {Bib}.OFR220 (OTPROF, OTDESI, OTFICH, OTORIG, OTPMOD) VALUES (?, ?, ?, 'S', ?)
                """;
            cmd.Parameters.Valeur(Blanc(profil));
            cmd.Parameters.Valeur(designation);
            cmd.Parameters.Binaire(docx);
            cmd.Parameters.Valeur(auteur);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        // Identité rendue par la base ; à défaut le plus grand identifiant de ce profil et de cette désignation
        await using var dernier = Commande(cnx, $"""
            SELECT MAX(OTID) FROM {Bib}.OFR220 WHERE OTPROF = ? AND OTDESI = ?
            """, Blanc(profil), designation);
        return Convert.ToInt32(await dernier.ExecuteScalarAsync(ct));
    }

    // docx null : seule la désignation change
    public async Task ModifierTexteTypeAsync(int id, string designation, string profil, byte[]? docx, string auteur, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = docx is null
            ? $"UPDATE {Bib}.OFR220 SET OTDESI = ?, OTPROF = ?, OTDMOD = CURRENT TIMESTAMP, OTPMOD = ? WHERE OTID = ?"
            : $"UPDATE {Bib}.OFR220 SET OTDESI = ?, OTPROF = ?, OTFICH = ?, OTORIG = 'S', OTDMOD = CURRENT TIMESTAMP, OTPMOD = ? WHERE OTID = ?";
        cmd.Parameters.Valeur(designation);
        cmd.Parameters.Valeur(Blanc(profil));
        if (docx is not null) cmd.Parameters.Binaire(docx);
        cmd.Parameters.Valeur(auteur);
        cmd.Parameters.Valeur(id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SupprimerTexteTypeAsync(int id, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"DELETE FROM {Bib}.OFR220 WHERE OTID = ?", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static string Blanc(string valeur) => valeur.Trim() == "" ? " " : valeur.Trim();

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return cnx;
    }

    private static OdbcCommand Commande(OdbcConnection cnx, string sql, params object?[] valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return cmd;
    }
}

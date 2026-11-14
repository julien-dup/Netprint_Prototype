using System.Data.Odbc;
using NetPrint.Socle.Donnees;

namespace NetPrint.Noyau.Canevas;

// Lecture des canevas de texte (ARC015F : lignes ; ARC010F : type B brochure / L liasse), pour CanevasTexte
public static class CanevasTexteDb2
{
    // Lignes des canevas des chapitres demandés (ARC015F), en français et dans la langue donnée
    public static async Task<List<LigneCanevas>> LireAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, IReadOnlyList<string> chapitres,
        string langue, CancellationToken ct)
    {
        var lignes = new List<LigneCanevas>();
        if (chapitres.Count == 0) return lignes;
        await using var cmd = cnx.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
            SELECT RTYPD, RCAT, RSCAT, RCHAP, ARLANG, ARNLIG, ARTXT, ARDB, ARTLIG FROM {b}.ARC015F
            WHERE RSOC = ? AND RCHAP IN ({string.Join(", ", chapitres.Select(_ => "?"))}) AND ARLANG IN (' ', ?)
            ORDER BY RCHAP, ARNLIG
            """;
        cmd.Parameters.Valeur(societe);
        foreach (var c in chapitres) cmd.Parameters.Valeur(c == "" ? " " : c);
        cmd.Parameters.Valeur(langue == "" ? " " : langue);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
            lignes.Add(new LigneCanevas(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Texte(3), rd.Texte(4), rd.Entier(5),
                rd.IsDBNull(6) ? "" : Convert.ToString(rd.GetValue(6))!.TrimEnd(), rd.Texte(7) == "O", rd.Texte(8)));
        return lignes;
    }

    // Type du canevas (ARC010F.ARTYPE : B brochure, L liasse) de la même clé que ses lignes ; « » s'il n'a pas d'en-tête
    public static async Task<string> TypeAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, LigneCanevas ligne, CancellationToken ct)
    {
        await using var cmd = cnx.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT ARTYPE FROM {b}.ARC010F WHERE RSOC = ? AND RTYPD = ? AND RCAT = ? AND RSCAT = ? AND RCHAP = ? AND ARLANG = ?";
        foreach (var v in new object[] { societe, Blanc(ligne.TypeProduit), Blanc(ligne.Categorie), Blanc(ligne.SousCategorie), ligne.Chapitre, Blanc(ligne.Langue) })
            cmd.Parameters.Valeur(v);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        return await rd.ReadAsync(ct) ? rd.Texte(0) : "";
    }

    private static object Blanc(string v) => v == "" ? " " : v;
}

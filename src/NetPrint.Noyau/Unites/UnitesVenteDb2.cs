using System.Data.Odbc;
using NetPrint.Socle.Donnees;

namespace NetPrint.Noyau.Unites;

// =====================================================================
// Lecture commune des unités de vente proposées dans les listes (AA00083 'UV', voir ListeUnitesVente) : la couche Donnees
// de chaque module l'appelle avec sa connexion (et sa transaction), à côté de ses autres listes.
// Un argument en double (« LC » : « Le cent » et « Hundred » en société 8) ne donne qu'une unité : MAX(TLIB1), comme la
// saisie des commandes.
// =====================================================================
public static class UnitesVenteDb2
{
    public static string Requete(string bibliotheque) => $"""
        SELECT RARG, MAX(TLIB1), MAX(TNUM) FROM {bibliotheque}.AA00083
        WHERE RSOC = ? AND RTABLE = 'UV' AND TTAG <> '*' AND LENGTH(RTRIM(RARG)) = 2 AND RARG <> '..'
        GROUP BY RARG
        """;

    public static async Task<IReadOnlyList<UniteDeVente>> LireAsync(OdbcConnection cnx, OdbcTransaction? tx, string bibliotheque,
        int societe, CancellationToken ct)
    {
        await using var cmd = cnx.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = Requete(bibliotheque);
        cmd.Parameters.Valeur(societe);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var unites = new List<UniteDeVente>();
        while (await rd.ReadAsync(ct))
            unites.Add(new UniteDeVente(rd.Texte(0), rd.Texte(1), rd.IsDBNull(2) ? 0 : Convert.ToInt64(rd.GetValue(2))));
        return ListeUnitesVente.Filtrer(unites);
    }
}

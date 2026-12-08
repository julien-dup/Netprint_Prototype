using System.Data.Common;
using System.Data.Odbc;
using System.Globalization;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Atelier.Donnees;

// Lecteur d'une requête paramétrée qui libère aussi sa commande (chaîne vide passée en blanc, comme les zones CHAR).
// Repris du module Sorties de fabrication ; commun aux familles de la tablette (socle).
internal sealed class Lecteur(OdbcCommand commande, DbDataReader lecteur) : IAsyncDisposable
{
    public static async Task<Lecteur> ExecuterAsync(OdbcConnection cnx, OdbcTransaction? tx, string sql, CancellationToken ct,
        params object?[] valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        try
        {
            foreach (var v in valeurs) cmd.Parameters.Valeur(v is string t && t == "" ? " " : v);
            return new Lecteur(cmd, await cmd.ExecuteReaderAsync(ct));
        }
        catch
        {
            await cmd.DisposeAsync();
            throw;
        }
    }

    public Task<bool> ReadAsync(CancellationToken ct) => lecteur.ReadAsync(ct);
    public string Texte(int i) => lecteur.Texte(i);
    public int Entier(int i) => lecteur.Entier(i);
    public decimal Nombre(int i) => lecteur.Nombre(i);
    public bool Nul(int i) => lecteur.IsDBNull(i);

    // Date ou horodatage mis en forme (jj/mm/aaaa, heure si elle n'est pas minuit) ; date AAAAMMJJ numérique aussi ; vide si
    // nulle ou à zéro
    public string Date(int i)
    {
        if (lecteur.IsDBNull(i)) return "";
        var v = lecteur.GetValue(i);
        if (v is DateTime d)
            return d.TimeOfDay == TimeSpan.Zero ? d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : d.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        var t = Convert.ToString(v, CultureInfo.InvariantCulture)?.Trim() ?? "";
        if (t.Length == 8 && int.TryParse(t, out var n) && n > 0 && BaseDb2.Date(n / 10000, n / 100 % 100, n % 100) is { } jour)
            return jour.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        return t is "0" or "00000000" ? "" : t;
    }

    public async ValueTask DisposeAsync()
    {
        await lecteur.DisposeAsync();
        await commande.DisposeAsync();
    }
}

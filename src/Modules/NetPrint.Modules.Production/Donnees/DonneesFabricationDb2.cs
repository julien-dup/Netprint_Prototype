using System.Data;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Données de fabrication (DOS570) : AB007 (constantes), AB0071 (variables F7LB01..24), AB001.CCFOLI / CCEMBP, DOS020 (libellés)
internal sealed class DonneesFabricationDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    private static string Colonnes(string prefixe, string format) =>
        string.Join(", ", Enumerable.Range(1, DonneesFabricationSaisie.NombreVariables).Select(i => prefixe + string.Format(format, i)));

    // avecSaisie = false : en-tête et variables de la nature seulement (contrôles de l'enregistrement)
    public async Task<DonneesFabricationLues?> LireAsync(int societe, int numero, string cle, int? representant, CancellationToken ct,
        bool avecSaisie = true)
    {
        var b = Bib;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync(ct);
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        const int n = DonneesFabricationSaisie.NombreVariables;
        DonneesFabricationLues lu;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT a.CCTYPC, a.CCDES1, a.CCTAGS, COALESCE(n.NDLIB, ''),
                   {Colonnes("COALESCE(n.NDTX", "{0:00}, '')")}, {Colonnes("COALESCE(n.NDOB", "{0:00}, 'N')")}
            FROM {b}.AB001 a
            LEFT OUTER JOIN {b}.AA0009 c ON c.RSOC = a.RSOC AND c.RCAT = a.CCAT
            LEFT OUTER JOIN {b}.DOS020 n ON n.RSOC = a.RSOC AND DIGITS(n.RNATD) = c.TNATD   -- TNATD CHAR(2), RNATD NUMERIC(2) : '02' = DIGITS(2)
            WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
            var variables = Enumerable.Range(0, n).Where(i => rd.Texte(4 + i) != "")
                .Select(i => new VariableFabrication(i + 1, rd.Texte(4 + i), rd.Texte(4 + n + i) == "O")).ToList();
            lu = new DonneesFabricationLues(numero, cle, rd.Texte(0) == "2" ? TypeDossier.Of : TypeDossier.CommandeSimple, rd.Texte(1),
                rd.Texte(2) != "", false, rd.Texte(3), variables, new DonneesFabricationSaisie(), "");
        }
        return avecSaisie ? lu with { Saisie = await new Lecture(cnx, null, b).SaisieAsync(societe, numero, cle, ct) } : lu;
    }

    public async Task EnregistrerAsync(int societe, string profil, int numero, string cle, DonneesFabricationSaisie saisie, string empreinte,
        Func<DonneesFabricationSaisie, string> empreinteDe, int? representant, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync(ct);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var valide = false;
        try
        {
            await EnregistrerDansAsync(cnx, tx, Bib, societe, profil, numero, cle, saisie, empreinte, empreinteDe, DateTime.Now, ct, representant);
            await tx.CommitAsync(ct);
            valide = true;
        }
        finally
        {
            if (!valide) await tx.RollbackAsync(CancellationToken.None);
        }
    }

    internal static async Task EnregistrerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string profil, int numero, string cle,
        DonneesFabricationSaisie s, string empreinte, Func<DonneesFabricationSaisie, string> empreinteDe, DateTime maintenant, CancellationToken ct,
        int? representant = null)
    {
        async Task<int> Executer(string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            return await cmd.ExecuteNonQueryAsync(ct);
        }
        var (dateDossier, compteGeneral, compteClient) = await VerrouDossierDb2.VerrouillerAsync(cnx, tx, b, societe, numero, cle, representant,
            "ses données de fabrication ne peuvent plus être modifiées", ct);
        var actuel = await new Lecture(cnx, tx, b).SaisieAsync(societe, numero, cle, ct);
        if (empreinteDe(actuel) != empreinte)
            throw new RegleMetierException("Les données de fabrication ont été modifiées par un autre utilisateur depuis leur ouverture : rechargez le dossier.");

        static object Blanc(string v) => v == "" ? " " : v;
        static string ON(bool v) => v ? "O" : "N";
        await Executer($"UPDATE {b}.AB001 SET CCEMBP = ?, CCFOLI = ? WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?",
            s.CartonsPar is > 0 ? s.CartonsPar : s.PaquetagePar ?? 0, s.Foliotage ?? 0, societe, numero, cle);

        var constantes = new Dictionary<string, object?>
        {
            ["F7EMBP"] = s.PaquetagePar ?? 0, ["F7CART"] = s.CartonsPar ?? 0, ["F7KRAF"] = ON(s.SousKraft), ["F7THER"] = ON(s.Thermo),
            ["F7PALT"] = ON(s.Palette), ["F7DIV"] = Blanc(s.Autres),
        };
        if (await Executer($"UPDATE {b}.AB007 SET {string.Join(", ", constantes.Keys.Select(k => k + " = ?"))} WHERE RSOC = ? AND RDOSS = ? AND F7DCLE = ?",
                [.. constantes.Values, societe, numero, cle]) == 0)
            await TablesDb2.InsererAsync(cnx, tx, b, "AB007",
                new Dictionary<string, object?>(constantes) { ["RSOC"] = societe, ["RDOSS"] = numero, ["F7DCLE"] = cle, ["F7TYPD"] = " " }, ct);

        var variables = Enumerable.Range(0, DonneesFabricationSaisie.NombreVariables).ToDictionary(i => $"F7LB{i + 1:00}", i => (object?)Blanc(s.Variables[i]));
        if (await Executer($"UPDATE {b}.AB0071 SET {string.Join(", ", variables.Keys.Select(k => k + " = ?"))} WHERE RSOC = ? AND RDOSS = ? AND F7DCLE = ?",
                [.. variables.Values, societe, numero, cle]) == 0)
            await TablesDb2.InsererAsync(cnx, tx, b, "AB0071",
                new Dictionary<string, object?>(variables) { ["RSOC"] = societe, ["RDOSS"] = numero, ["F7DCLE"] = cle }, ct);

        await HistoriqueDossierDb2.AjouterAsync(cnx, tx, b, societe, numero, cle, compteGeneral, compteClient, profil, "FA", dateDossier, maintenant, ct);
    }

    // Saisie enregistrée (lecture, et relecture dans la transaction pour l'empreinte) ; sans AB007 : cartons par = CCEMBP
    private sealed class Lecture(OdbcConnection cnx, OdbcTransaction? tx, string b)
    {
        public async Task<DonneesFabricationSaisie> SaisieAsync(int societe, int numero, string cle, CancellationToken ct)
        {
            const int n = DonneesFabricationSaisie.NombreVariables;
            await using var rd = await Db2Production.Lire(cnx, tx, $"""
                SELECT a.CCFOLI, a.CCEMBP, CASE WHEN f.RSOC IS NULL THEN 0 ELSE 1 END, COALESCE(f.F7EMBP, 0), COALESCE(f.F7CART, 0),
                       COALESCE(f.F7KRAF, 'N'), COALESCE(f.F7THER, 'N'), COALESCE(f.F7PALT, 'N'), COALESCE(f.F7DIV, ''),
                       {Colonnes("COALESCE(v.F7LB", "{0:00}, '')")}
                FROM {b}.AB001 a
                LEFT OUTER JOIN {b}.AB007 f ON f.RSOC = a.RSOC AND f.RDOSS = a.RDOSS AND f.F7DCLE = a.CCDCLE
                LEFT OUTER JOIN {b}.AB0071 v ON v.RSOC = a.RSOC AND v.RDOSS = a.RDOSS AND v.F7DCLE = a.CCDCLE
                WHERE a.RSOC = ? AND a.RDOSS = ? AND a.CCDCLE = ?
                """, ct, societe, numero, cle);
            if (!await rd.ReadAsync(ct)) throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus.");
            long? N(decimal x) => x == 0 ? null : (long)x;
            var existe = rd.Entier(2) == 1;
            return new DonneesFabricationSaisie
            {
                Foliotage = N(rd.Nombre(0)), PaquetagePar = N(rd.Nombre(3)), CartonsPar = existe ? N(rd.Nombre(4)) : N(rd.Nombre(1)),
                SousKraft = rd.Texte(5) == "O", Thermo = rd.Texte(6) == "O", Palette = rd.Texte(7) == "O", Autres = rd.Texte(8),
                Variables = [.. Enumerable.Range(0, n).Select(i => rd.Texte(9 + i))],
            };
        }
    }
}

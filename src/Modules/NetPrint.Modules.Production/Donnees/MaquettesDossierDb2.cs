using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Maquettes d'un dossier (DOSMAQ) : AB001 (CCMAQ, CCTAGS), ABMAQ (dates en année / mois / jour) ; enregistrement ABMAQ, AB0019,
// DIR100, DOS040 en une transaction
internal sealed class MaquettesDossierDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    public async Task<MaquettesLues?> LireAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return await LireDansAsync(cnx, null, Bib, societe, numero, cle, representant, ct);
    }

    internal static async Task<MaquettesLues?> LireDansAsync(OdbcConnection cnx, OdbcTransaction? tx, string b, int societe, int numero, string cle,
        int? representant, CancellationToken ct)
    {
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        string designation;
        bool solde, prevue;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT TRIM(a.CCDES1), a.CCTAGS, a.CCMAQ FROM {b}.AB001 a WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)}
            """, ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
            (designation, solde, prevue) = (rd.Texte(0), rd.Texte(1) != "", rd.Texte(2) == "O");
        }
        var maquettes = new List<Maquette>();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT F9LIG, F9DTEA, F9DTEM, F9DTEJ, F9DTRA, F9DTRM, F9DTRJ, F9DTLA, F9DTLM, F9DTLJ, F9NJRL, F9OBS
            FROM {b}.ABMAQ WHERE RSOC = ? AND RDOSS = ? AND F9DCLE = ? ORDER BY F9LIG
            """, ct, societe, numero, cle))
            while (await rd.ReadAsync(ct))
                maquettes.Add(new Maquette
                {
                    Ligne = rd.Entier(0), Envoi = Date(rd, 1), Retour = Date(rd, 4), Relance = Date(rd, 7),
                    JoursRelance = rd.Entier(10) is > 0 and var j ? j : null, Observation = rd.Texte(11),
                });
        return new MaquettesLues(numero, cle, designation, solde, prevue, false, maquettes, "");
    }

    private static DateOnly? Date(DbDataReader rd, int i) => BaseDb2.Date(rd.Entier(i), rd.Entier(i + 1), rd.Entier(i + 2));
    private static int Jour(DateOnly? d) => d is { } x ? BaseDb2.AAAAMMJJ(x) : 0;

    public Task EnregistrerAsync(int societe, string profil, int numero, string cle, IReadOnlyList<Maquette> maquettes, string empreinte,
        Func<IEnumerable<Maquette>, string> empreinteDe, int? representant, CancellationToken ct, ICollection<EvenementDossier>? ecrits = null) =>
        Db2Production.EnTransactionAsync(config, (cnx, tx) => EnregistrerDansAsync(cnx, tx, Bib, societe, profil, numero, cle, maquettes, empreinte,
            empreinteDe, DateTime.Now, representant, ct, ecrits), ct);

    internal static async Task EnregistrerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string profil, int numero, string cle,
        IReadOnlyList<Maquette> saisies, string empreinte, Func<IEnumerable<Maquette>, string> empreinteDe, DateTime maintenant, int? representant,
        CancellationToken ct, ICollection<EvenementDossier>? ecrits = null)
    {
        var (dateDossier, compteGeneral, compteClient) = await VerrouDossierDb2.VerrouillerAsync(cnx, tx, b, societe, numero, cle, representant,
            "ses maquettes ne peuvent plus être modifiées", ct);
        var actuel = await LireDansAsync(cnx, tx, b, societe, numero, cle, representant, ct)
                     ?? throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus.");
        if (empreinteDe(actuel.Maquettes) != empreinte)
            throw new RegleMetierException("Les maquettes ont été modifiées par un autre utilisateur depuis leur ouverture : rechargez-les.");
        if (empreinteDe(saisies) == empreinte) return;                 // rien de changé : rien d'écrit
        if (!actuel.MaquettePrevue) throw new RegleMetierException("L'en-tête du dossier ne prévoit plus de maquette.");

        async Task Executer(string sql, params object?[] valeurs)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, valeurs);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        var anciennes = actuel.Maquettes.ToDictionary(m => m.Ligne);
        var maquettes = saisies.Where(m => !m.Vide).Select(m => m.Copier()).ToList();
        foreach (var l in anciennes.Keys.Where(l => maquettes.All(m => m.Ligne != l)))
            await Executer($"DELETE FROM {b}.ABMAQ WHERE RSOC = ? AND RDOSS = ? AND F9DCLE = ? AND F9LIG = ?", societe, numero, cle, l);
        var suivant = anciennes.Keys.DefaultIfEmpty(0).Max() + 1;
        foreach (var m in maquettes)
        {
            var zones = new Dictionary<string, object?>
            {
                ["F9DTEA"] = m.Envoi?.Year ?? 0, ["F9DTEM"] = m.Envoi?.Month ?? 0, ["F9DTEJ"] = m.Envoi?.Day ?? 0,
                ["F9DTRA"] = m.Retour?.Year ?? 0, ["F9DTRM"] = m.Retour?.Month ?? 0, ["F9DTRJ"] = m.Retour?.Day ?? 0,
                ["F9DTLA"] = m.Relance?.Year ?? 0, ["F9DTLM"] = m.Relance?.Month ?? 0, ["F9DTLJ"] = m.Relance?.Day ?? 0,
                ["F9NJRL"] = m.JoursRelance ?? 0, ["F9OBS"] = m.Observation == "" ? " " : m.Observation,
            };
            var avant = m.Ligne > 0 ? anciennes.GetValueOrDefault(m.Ligne) : null;
            if (avant is not null)
                await Executer($"UPDATE {b}.ABMAQ SET {string.Join(", ", zones.Keys.Select(k => k + " = ?"))} WHERE RSOC = ? AND RDOSS = ? AND F9DCLE = ? AND F9LIG = ?",
                    [.. zones.Values, societe, numero, cle, m.Ligne]);
            else
            {
                m.Ligne = suivant++;
                await TablesDb2.InsererAsync(cnx, tx, b, "ABMAQ", new Dictionary<string, object?>(zones)
                {
                    ["RSOC"] = societe, ["RDOSS"] = numero, ["F9DCLE"] = cle, ["F9LIG"] = m.Ligne,
                }, ct);
            }
            // Premier envoi (sans retour ; une date d'envoi corrigée ne refait rien, comme TAGENV) : EEPR et marqueur MAQ 3 ;
            // retour nouveau : RMAQ et marqueur MAQ 4
            var commentaire = $"N° {m.Ligne} {m.Observation}".TrimEnd();
            if (m.Envoi is { } envoi && m.Retour is null && avant?.Envoi is null)
            {
                await EvenementsDossierDb2.AjouterAsync(cnx, tx, b, societe, numero, cle, "EEPR", MaquettesDossierService.TexteEvenement("EEPR", envoi),
                    m.Observation, profil, maintenant, ct, ecrits);
                await MarqueursAgendaDb2.EcrireMarqueurAsync(cnx, tx, b, societe, numero, cle, "MAQ", "3", commentaire, Jour(envoi), 0, maintenant, ct);
            }
            if (m.Envoi is { } e && m.Retour is { } retour && retour != avant?.Retour)
            {
                await EvenementsDossierDb2.AjouterAsync(cnx, tx, b, societe, numero, cle, "RMAQ", MaquettesDossierService.TexteEvenement("RMAQ", retour),
                    m.Observation, profil, maintenant, ct, ecrits);
                await MarqueursAgendaDb2.EcrireMarqueurAsync(cnx, tx, b, societe, numero, cle, "MAQ", "4", commentaire, Jour(e), Jour(retour), maintenant, ct);
            }
        }
        // Dernière maquette envoyée retirée : le marqueur repasse « prévue » (statut 2, comme l'en-tête sans maquette saisie)
        if (maquettes.Count == 0 && actuel.Maquettes.Any(m => m.Envoi is not null))
            await MarqueursAgendaDb2.EcrireMarqueurAsync(cnx, tx, b, societe, numero, cle, "MAQ", "2", "", 0, 0, maintenant, ct);
        await HistoriqueDossierDb2.AjouterAsync(cnx, tx, b, societe, numero, cle, compteGeneral, compteClient, profil, "BT", dateDossier, maintenant, ct);
    }
}

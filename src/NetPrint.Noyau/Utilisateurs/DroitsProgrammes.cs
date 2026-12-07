using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Utilisateurs;

// =====================================================================
// Droits PRT000P1 d'un programme pour un profil (le profil prime sur son groupe AI00F.AGROUP) : options AOPT01 à
// AOPT08 = Total, Création, Modification, Suppression, Visualisation, Calcul, Édition, MAJ ; « ** » = interdit.
// Dans le 5250, le menu les contrôle avant d'appeler le programme (PRTAUTO). Aucune ligne : tout est permis.
// Droits nouveaux à refus par défaut (PRTENTRA, familles MCP*, connexion Entra ID) : LireExplicitesAsync, null = aucune ligne.
// Même lecture que DroitsFacturationDb2 (Facturation) et OprDb2 (Logistique), à y rebrancher.
// =====================================================================
public sealed record OptionsProgramme(IReadOnlyList<string> Options)
{
    public static readonly OptionsProgramme Aucune = new([]);

    private bool Interdit(int i) => Options.Count > i && Options[i].Trim() == "**";

    public bool Total => Interdit(0);
    public bool Creation => Interdit(1);
    public bool Modification => Interdit(2);
    public bool Suppression => Interdit(3);
    public bool Visualisation => Interdit(4);
    public bool Calcul => Interdit(5);
    public bool Edition => Interdit(6);
    public bool Maj => Interdit(7);
}

public interface IDroitsProgrammes
{
    // Options interdites du programme pour le profil ; Aucune si rien n'est paramétré
    Task<OptionsProgramme> LireAsync(string programme, string profil, CancellationToken ct = default);

    // Même lecture (ligne du profil, sinon de son groupe), mais null s'il n'y a aucune ligne : pour les droits à refus
    // par défaut (spec 2026-12-04, § 5.2). Mode démo sans IBM i : null (refusé).
    Task<OptionsProgramme?> LireExplicitesAsync(string programme, string profil, CancellationToken ct = default);
}

internal sealed class DroitsProgrammesDb2(IConfiguration config, IHostEnvironment env) : IDroitsProgrammes
{
    public async Task<OptionsProgramme> LireAsync(string programme, string profil, CancellationToken ct = default)
    {
        // Mode démo sans IBM i configuré : tout est permis
        if (DemoSansBase) return OptionsProgramme.Aucune;
        return await LireExplicitesAsync(programme, profil, ct) ?? OptionsProgramme.Aucune;
    }

    public async Task<OptionsProgramme?> LireExplicitesAsync(string programme, string profil, CancellationToken ct = default)
    {
        // Mode démo sans IBM i configuré : rien n'est paramétré, donc refusé pour les droits à refus par défaut
        if (DemoSansBase) return null;

        var bib = BaseDb2.Bibliotheque(config);
        profil = profil.Trim().ToUpperInvariant();
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);

        async Task<OptionsProgramme?> OptionsAsync(string condition, string valeur)
        {
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = $"""
                SELECT AOPT01, AOPT02, AOPT03, AOPT04, AOPT05, AOPT06, AOPT07, AOPT08 FROM {bib}.PRT000P1
                WHERE APGM = ? AND {condition} FETCH FIRST 1 ROW ONLY
                """;
            cmd.Parameters.Valeur(programme);
            cmd.Parameters.Valeur(valeur);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            if (!await rd.ReadAsync(ct)) return null;
            return new OptionsProgramme(Enumerable.Range(0, 8)
                .Select(i => rd.IsDBNull(i) ? "" : Convert.ToString(rd.GetValue(i))!.Trim()).ToList());
        }

        if (await OptionsAsync("AUSR = ?", profil) is { } duProfil) return duProfil;
        string groupe;
        await using (var cmd = cnx.CreateCommand())
        {
            cmd.CommandText = $"SELECT AGROUP FROM {bib}.AI00F WHERE RPRF = ? FETCH FIRST 1 ROW ONLY";
            cmd.Parameters.Valeur(profil);
            groupe = Convert.ToString(await cmd.ExecuteScalarAsync(ct))?.Trim() ?? "";
        }
        if (groupe == "") return null;
        return await OptionsAsync("AGROUP = ? AND AUSR = ' '", groupe);
    }

    private bool DemoSansBase =>
        ModeDemo.Actif(config, env) && string.IsNullOrWhiteSpace(config.GetConnectionString(BaseDb2.NomChaine));
}

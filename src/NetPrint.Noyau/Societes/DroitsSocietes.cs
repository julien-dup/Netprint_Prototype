using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Societes;

// =====================================================================
// Droit d'un profil sur une société : ligne PRT000P1 au programme « STE » suivi du n° de société sur 4 chiffres
// (STE0008), celle du profil (AGROUP à blanc, AUSR = profil), sinon celle de son groupe AI00F.AGROUP (AUSR à blanc),
// comme PRT810 de NP11. Société interdite quand l'option « Total » (AOPT01) de cette ligne vaut « ** », comme pour tout
// programme (PRT000P1). Recette du 27/11 : la réactivation d'un profil sur une société garde la ligne et vide ses
// options ; PRT810, lui, refuse dès que la ligne existe (indicateur 70, message SOC0004). Pas de ligne : autorisée.
// Contrôlé à la connexion et au changement de société (EndpointsCompte), décision de Julien du 27/11.
// =====================================================================
public interface IDroitsSocietes
{
    Task<bool> ProfilAutoriseAsync(int societe, string profil, CancellationToken ct = default);
}

internal sealed class DroitsSocietesDb2(IConfiguration config, IHostEnvironment env) : IDroitsSocietes
{
    // Programme PRT000P1 de l'interdiction de la société : « STE » + n° sur 4 chiffres (MOVE RSOC 4,0 dans PGM de PRT810)
    public static string Programme(int societe) => $"STE{societe:0000}";

    public async Task<bool> ProfilAutoriseAsync(int societe, string profil, CancellationToken ct = default)
    {
        // Mode démo sans IBM i configuré : pas de contrôle (comme le nom de la société, SocietesDb2)
        if (ModeDemo.Actif(config, env) && string.IsNullOrWhiteSpace(config.GetConnectionString(BaseDb2.NomChaine)))
            return true;

        var bib = BaseDb2.Bibliotheque(config);
        var programme = Programme(societe);
        profil = profil.Trim().ToUpperInvariant();
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);

        async Task<object?> ValeurAsync(string sql, params object[] parametres)
        {
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = sql;
            foreach (var p in parametres) cmd.Parameters.Valeur(p);
            var res = await cmd.ExecuteScalarAsync(ct);
            return res is DBNull ? null : res;
        }

        // Ligne du profil, sinon de son groupe (PRT810 : CHAIN profil, sinon CHAIN groupe) ; « ** » en AOPT01 = interdite
        var option = $"SELECT AOPT01 FROM {bib}.PRT000P1 WHERE APGM = ?";
        var total = await ValeurAsync($"{option} AND AGROUP = ' ' AND AUSR = ? FETCH FIRST 1 ROW ONLY", programme, profil);
        if (total is null)
        {
            var groupe = Convert.ToString(await ValeurAsync($"SELECT AGROUP FROM {bib}.AI00F WHERE RPRF = ? FETCH FIRST 1 ROW ONLY", profil))?.Trim() ?? "";
            if (groupe != "") total = await ValeurAsync($"{option} AND AGROUP = ? AND AUSR = ' ' FETCH FIRST 1 ROW ONLY", programme, groupe);
        }
        return Convert.ToString(total)?.Trim() != "**";
    }
}

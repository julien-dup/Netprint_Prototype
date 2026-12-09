using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Droits;

// =====================================================================
// Droit d'un profil sur une société dans l'ancien système : SQL repris sans changement de l'ancienne lecture
// (DroitsSocietesDb2, 27/11/2026). Ligne PRT000P1 au programme « STE » suivi du n° de société sur 4 chiffres (STE0008),
// celle du profil (AGROUP à blanc, AUSR = profil), sinon celle de son groupe AI00F.AGROUP (AUSR à blanc), comme PRT810 de
// NP11. Société interdite quand l'option « Total » (AOPT01) de cette ligne vaut « ** », comme pour tout programme. Recette
// du 27/11 : la réactivation d'un profil sur une société garde la ligne et vide ses options ; PRT810, lui, refuse dès que
// la ligne existe (indicateur 70, message SOC0004). Pas de ligne : autorisée.
// Ce n'est PAS la règle standard des programmes (DroitsProgrammesDb2) : ici la ligne du profil doit avoir AGROUP à blanc,
// une ligne à profil et groupe renseignés est ignorée. Comportement d'origine conservé à l'identique (la reprise fait de
// même : AncienSysteme.LigneSociete).
// =====================================================================
internal sealed class SocietesAnciennesDb2(IConfiguration config, IHostEnvironment env) : ISocietesAnciennes
{
    public async Task<bool> AutoriseeAsync(int societe, string profil, CancellationToken ct)
    {
        // Mode démo sans IBM i configuré : pas de contrôle (comme le nom de la société, SocietesDb2)
        if (ModeDemo.Actif(config, env) && string.IsNullOrWhiteSpace(config.GetConnectionString(BaseDb2.NomChaine)))
            return true;

        var bib = BaseDb2.Bibliotheque(config);
        var programme = SourceDroitsAncienne.ProgrammeSociete(societe);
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

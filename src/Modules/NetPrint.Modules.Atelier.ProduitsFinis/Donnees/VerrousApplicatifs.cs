using System.Data.Odbc;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Donnees;

// Verrous applicatifs PRTLCK (« DOSSIER » de l'OF…), vus par les écrans AS/400, le WinDev et les sorties de fabrication.
// Repris du module Sorties de fabrication (un module ne référence pas un autre module). Clé unique (PLFIC, PLCLE) :
// l'insertion échoue si le verrou est déjà posé, même par une validation simultanée.
internal static class VerrousApplicatifs
{
    // Verrou déjà posé : RefusAtelierException « {message} {détenteur}. »
    public static async Task PoserAsync(OdbcConnection cnx, string bib, string fichier, string cle, string profil, string message, CancellationToken ct)
    {
        try
        {
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = $"INSERT INTO {bib}.PRTLCK (PLFIC, PLCLE, PLPROF) VALUES (?, ?, ?)";
            cmd.Parameters.Valeur(fichier);
            cmd.Parameters.Valeur(cle);
            cmd.Parameters.Valeur(profil);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        // Clé en double (SQL0803) : le pilote IBM i renvoie 23000 ou 23505 selon les cas
        catch (OdbcException ex) when (ex.Errors.Count > 0 && ex.Errors[0].SQLState is "23505" or "23000")
        {
            var detenteur = "un autre poste";
            await using (var rd = await Lecteur.ExecuterAsync(cnx, null, $"SELECT PLPROF FROM {bib}.PRTLCK WHERE PLFIC = ? AND PLCLE = ?", ct, fichier, cle))
                if (await rd.ReadAsync(ct)) detenteur = rd.Texte(0);
            throw new RefusAtelierException($"{message} {detenteur}.");
        }
    }

    public static async Task LeverAsync(OdbcConnection cnx, string bib, string fichier, string cle, string profil, ILogger? journal = null)
    {
        try
        {
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = $"DELETE FROM {bib}.PRTLCK WHERE PLFIC = ? AND PLCLE = ? AND PLPROF = ?";
            cmd.Parameters.Valeur(fichier);
            cmd.Parameters.Valeur(cle);
            cmd.Parameters.Valeur(profil);
            await cmd.ExecuteNonQueryAsync();
        }
        catch (OdbcException ex)
        {
            // verrou orphelin : se supprime comme ceux des écrans AS/400 ; signalé dans les journaux pour pouvoir le retrouver
            journal?.LogWarning(ex, "Verrou PRTLCK non levé : fichier {Fichier}, clé {Cle}, profil {Profil}", fichier, cle, profil);
        }
    }
}

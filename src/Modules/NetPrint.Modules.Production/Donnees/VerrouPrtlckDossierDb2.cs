using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// Verrou de modification d'un dossier (PRTLCK), le même que DOS510 / DOS500S (SPMAJE / SPRABE) et que la logistique :
// PLFIC = 'DOSSIER', PLCLE = société (4) + n° (5) + clé (1), PLPROF = profil. Revue du 16/11 : sans lui, un dossier pouvait être
// modifié en même temps en 5250 et dans l'application. (Le verrou de ligne AB001 de la transaction d'un chapitre est dans
// VerrouDossierDb2.)
internal sealed class VerrouPrtlckDossierDb2(IConfiguration config)
{
    public const string Fichier = "DOSSIER";

    private string Bib => BaseDb2.Bibliotheque(config);

    public static string Cle(int societe, int numero, string cle) => $"{societe:0000}{numero:00000}{(string.IsNullOrEmpty(cle) ? " " : cle)}";

    // null si le verrou est posé (ou déjà détenu par ce profil), sinon le profil qui le détient
    public async Task<string?> PoserAsync(int societe, int numero, string cle, string profil, CancellationToken ct)
    {
        profil = profil.Trim().ToUpperInvariant();
        var plcle = Cle(societe, numero, cle);
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        var detenteur = await DetenteurAsync(cnx, plcle, ct);
        if (detenteur == profil) return null;           // réouverture, ou session précédente interrompue
        if (detenteur is not null) return detenteur;
        try
        {
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = $"INSERT INTO {Bib}.PRTLCK (PLFIC, PLCLE, PLPROF) VALUES (?, ?, ?)";
            cmd.Parameters.Valeur(Fichier);
            cmd.Parameters.Valeur(plcle);
            cmd.Parameters.Valeur(profil);
            await cmd.ExecuteNonQueryAsync(ct);
            return null;
        }
        catch (OdbcException)
        {
            // Clé unique : un autre poste vient de poser le verrou
            return await DetenteurAsync(cnx, plcle, ct) ?? "inconnu";
        }
    }

    // Ne lève que son propre verrou
    public async Task LeverAsync(int societe, int numero, string cle, string profil, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"DELETE FROM {Bib}.PRTLCK WHERE PLFIC = ? AND PLCLE = ? AND PLPROF = ?";
        cmd.Parameters.Valeur(Fichier);
        cmd.Parameters.Valeur(Cle(societe, numero, cle));
        cmd.Parameters.Valeur(profil.Trim().ToUpperInvariant());
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<string?> DetenteurAsync(OdbcConnection cnx, string plcle, CancellationToken ct)
    {
        await using var rd = await Db2Production.Lire(cnx, null, $"SELECT PLPROF FROM {Bib}.PRTLCK WHERE PLFIC = ? AND PLCLE = ?", ct, Fichier, plcle);
        return await rd.ReadAsync(ct) ? rd.Texte(0).Trim().ToUpperInvariant() : null;
    }
}

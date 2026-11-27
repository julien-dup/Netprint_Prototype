using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Utilisateurs;

// Profils utilisateurs NetPrint (AI00F)
public interface IUtilisateurs
{
    // Le profil est-il déclaré dans NetPrint (une ligne AI00F) ? Contrôlé à la connexion, comme MenuNetprint : un profil
    // IBM i valide mais absent d'AI00F n'entre pas (sans groupe ni ligne PRT000P1, il aurait tous les droits).
    Task<bool> ExisteAsync(string profil, CancellationToken ct = default);

    // Adresse e-mail externe du profil (AI00F.ACMELE « BAL EMAIL EXTERNE ») ; "" si non renseignée.
    // Avec la connexion Entra ID, l'adresse viendra du compte de l'utilisateur.
    Task<string> EmailAsync(string profil, CancellationToken ct = default);
}

internal sealed class UtilisateursDb2(IConfiguration config, IHostEnvironment env) : IUtilisateurs
{
    public async Task<bool> ExisteAsync(string profil, CancellationToken ct = default)
    {
        // Mode démo sans IBM i configuré : pas de contrôle (comme la société, SocietesDb2)
        if (ModeDemo.Actif(config, env) && string.IsNullOrWhiteSpace(config.GetConnectionString(BaseDb2.NomChaine)))
            return true;

        var bib = BaseDb2.Bibliotheque(config);
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"SELECT 1 FROM {bib}.AI00F WHERE RPRF = ? FETCH FIRST 1 ROW ONLY";
        cmd.Parameters.Valeur(profil.Trim().ToUpperInvariant());
        return await cmd.ExecuteScalarAsync(ct) is not (null or DBNull);
    }

    public async Task<string> EmailAsync(string profil, CancellationToken ct = default)
    {
        var bib = BaseDb2.Bibliotheque(config);
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"SELECT ACMELE FROM {bib}.AI00F WHERE RPRF = ? FETCH FIRST 1 ROW ONLY";
        cmd.Parameters.Valeur(profil.Trim().ToUpperInvariant());
        var res = await cmd.ExecuteScalarAsync(ct);
        var email = res is null or DBNull ? "" : Convert.ToString(res)!.Trim();
        return email.Contains('@') ? email : "";
    }
}

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Utilisateurs;

// Utilisateurs de NetPrint, vus par leur profil (le code de la session). Position « Ancien » de Droits:Modele : AI00F.
// Position « Nouveau » : le nouveau modèle de droits (un utilisateur créé dans NetPrint n'a pas de ligne AI00F).
public interface IUtilisateurs
{
    // Le profil est-il déclaré dans NetPrint ? Contrôlé à la connexion, comme MenuNetprint.
    //   - Ancien : une ligne AI00F (un profil IBM i valide mais absent d'AI00F n'entre pas : sans groupe ni ligne PRT000P1,
    //     il aurait tous les droits) ;
    //   - Nouveau : un utilisateur actif porte ce code sur au moins une société (ou c'est le super-administrateur).
    Task<bool> ExisteAsync(string profil, CancellationToken ct = default);

    // Adresse e-mail externe du profil ; "" si non renseignée. Ancien : AI00F.ACMELE « BAL EMAIL EXTERNE ». Nouveau : le mail
    // externe de l'utilisateur qui porte ce code (fiche Utilisateurs) ; code inconnu du modèle ou porté par deux personnes
    // selon la société : AI00F, comme avant.
    // Avec la connexion Entra ID, l'adresse viendra du compte de l'utilisateur.
    Task<string> EmailAsync(string profil, CancellationToken ct = default);
}

// position et cache : fournis par l'application ; absents (tests, outils), tout se lit dans AI00F
internal sealed class UtilisateursDb2(IConfiguration config, IHostEnvironment env, NetPrint.Noyau.Droits.PositionDroits? position = null,
    NetPrint.Noyau.Droits.Nouveau.CacheModeleNouveau? cache = null) : IUtilisateurs
{
    private bool Nouveau => position is { Nouveau: true } && cache is not null;

    public async Task<bool> ExisteAsync(string profil, CancellationToken ct = default)
    {
        // Mode démo sans IBM i configuré : pas de contrôle (comme la société, SocietesDb2)
        if (ModeDemo.Actif(config, env) && string.IsNullOrWhiteSpace(config.GetConnectionString(BaseDb2.NomChaine)))
            return true;
        if (Nouveau) return (await cache!.LireAsync(ct)).ProfilConnu(profil);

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
        if (Nouveau && (await cache!.LireAsync(ct)).MelExterne(profil) is { } mel) return mel;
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

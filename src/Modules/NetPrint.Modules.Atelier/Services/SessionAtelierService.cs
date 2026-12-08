using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Atelier.Donnees;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Noyau.Societes;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Atelier.Services;

// Session de la tablette (IAtelier, socle) : opérateur, société, versions ouvertes, version de la session et droits
internal sealed class SessionAtelierService(AtelierDb2 db, IUtilisateurCourant utilisateur, ISocietes societes,
    IVersionCourante versionCourante, IServiceProvider services) : IAtelier
{
    public async Task<SessionAtelier> SessionAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        CompteAtelier compte;
        await using (var cnx = await db.OuvrirAsync(ct))
        {
            compte = await db.CompteAsync(cnx, u.Profil, ct)
                ?? throw new AccesAtelierRefuseException($"L'utilisateur {u.Profil} n'existe plus dans les comptes des terminaux (USERS_TAB).");
        }
        var versions = await versionCourante.AutoriseesAsync(ct);
        var version = await versionCourante.LireAsync(ct);
        var detail = version is not null && services.GetKeyedService<IDetailSessionAtelier>(version.Code) is { } d
            ? await d.DetailAsync(u.Societe, ct)
            : "";
        var nomSociete = u.NomSociete != "" ? u.NomSociete : await societes.LireNomAsync(u.Societe, ct) ?? "";
        return new SessionAtelier(compte.Login, compte.Nom, u.Societe, nomSociete, detail, version?.Code ?? "", versions, compte.Droits);
    }
}

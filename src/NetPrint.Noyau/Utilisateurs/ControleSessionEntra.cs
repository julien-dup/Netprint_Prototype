using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Utilisateurs;

// Revérification d'une session Entra ID en cours (spec 2026-12-04-connexion-entra-id-design, § 5.3) : l'organisation est
// toujours active, la correspondance mène toujours au même profil pour la société de la session, et ce profil est toujours
// déclaré (AI00F) et autorisé sur la société (PRT000P1 « STEssss »). Une panne de lecture lève une exception : le Socle
// laisse alors la session et réessaiera à la requête suivante.
public sealed class ControleSessionEntra(ICorrespondancesEntra correspondances, ControleAcces controle) : IControleSessionEntra
{
    public async Task<bool> ToujoursAutoriseeAsync(IdentiteEntra id, string profil, int societe, CancellationToken ct = default)
    {
        var organisation = await correspondances.OrganisationAsync(id.Tenant, ct);
        if (organisation is not { Active: true }) return false;

        var lignes = await correspondances.LignesAsync(id.Tenant, id.Objet, ct);
        var actuel = ResolutionProfil.Profil(lignes, societe);
        if (actuel is null || !string.Equals(actuel, profil, StringComparison.OrdinalIgnoreCase)) return false;

        var (erreur, _) = await controle.VerifierProfilEtSocieteAsync(actuel, societe, ct);
        if (ControleAcces.EstErreurDeLecture(erreur))
            throw new InvalidOperationException($"Lecture impossible pendant la revérification du profil {actuel} : {erreur}");
        return erreur is null;
    }
}

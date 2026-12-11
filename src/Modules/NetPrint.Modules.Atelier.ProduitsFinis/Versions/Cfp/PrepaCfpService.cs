using NetPrint.Modules.Atelier.ProduitsFinis.Donnees;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Versions.Cfp;

// Prépa de la version CFP (IPrepaCfp, lot CF2) : appelée par l'API propre à la version (ExigerVersion « CFP »). Session
// d'atelier exigée, droits AUTO_* relus à chaque appel, comme le service de la famille.
internal sealed class PrepaCfpService(ProduitsFinisDb2 db, IUtilisateurCourant utilisateur) : IPrepaCfp
{
    public async Task<PreBlCfp> PreBlAsync(int numero, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (numero <= 0) throw new RefusAtelierException("Le n° de pré-BL doit être saisi.");
        await using var cnx = await db.OuvrirAsync(ct);
        ProduitsFinisService.ExigerUnDe(await ProduitsFinisService.CompteAsync(db, cnx, u, ct),
            DroitsAtelier.SortiePrepa, DroitsAtelier.Expedition);
        return await db.PreBlCfpAsync(cnx, u.Societe, numero, ct) ?? throw new RefusAtelierException("Pré-BL non trouvé ou déjà livré.");
    }
}

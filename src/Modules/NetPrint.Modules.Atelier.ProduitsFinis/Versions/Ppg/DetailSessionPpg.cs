using NetPrint.Modules.Atelier.ProduitsFinis.Donnees;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;
using NetPrint.Modules.Atelier.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Versions.Ppg;

// Version PPG : nom du dépôt de réception après le nom de l'opérateur dans le bandeau (dépôt de PPGlogin, lot T0)
internal sealed class DetailSessionPpg(ProduitsFinisDb2 db) : IDetailSessionAtelier
{
    public async Task<string> DetailAsync(int societe, CancellationToken ct = default)
    {
        await using var cnx = await db.OuvrirAsync(ct);
        var depot = await ProduitsFinisService.DepotReceptionAsync(db, cnx, societe, ct);
        return depot == 0 ? "" : await db.NomDepotAsync(cnx, societe, depot, ct);
    }
}

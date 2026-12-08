using NetPrint.Modules.Atelier.ProduitsFinis.Donnees;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;
using NetPrint.Modules.Atelier.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Versions.Ppg;

// Version PPG : le dépôt de réception du paramétrage doit exister, comme dans PPGlogin (jointure B100F), lot T0
internal sealed class ControleConnexionPpg(ProduitsFinisDb2 db) : IControleConnexionAtelier
{
    public async Task<string?> ControlerAsync(int societe, CancellationToken ct = default)
    {
        await using var cnx = await db.OuvrirAsync(ct);
        var depot = await ProduitsFinisService.DepotReceptionAsync(db, cnx, societe, ct);
        return depot > 0 && await db.NomDepotAsync(cnx, societe, depot, ct) == ""
            ? $"Le dépôt de réception {depot} du paramétrage de l'atelier n'existe pas dans la société {societe}."
            : null;
    }
}

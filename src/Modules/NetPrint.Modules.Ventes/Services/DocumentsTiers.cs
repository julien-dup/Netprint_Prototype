using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Documents d'un client ou d'un prospect (FEN_Documents de ConsultationClients, table PRT059F) : liste, ouverture,
// ajout (7 Mo au plus, R10), suppression. Mêmes règles de nom que les documents d'un devis (D50008).
// ÉCART : la suppression suit le droit PRT000P1 « PCDOCUMENT » comme pour les devis (FEN_Documents des clients
// supprimait sans contrôle) ; le WinDev lisait le contenu de tous les documents à l'ouverture, ici seulement la liste.
// =====================================================================
public interface IDocumentsTiers
{
    // null si le tiers n'existe pas ou n'est pas accessible
    Task<DocumentsTiers?> LireAsync(CleTiers tiers, CancellationToken ct = default);

    // RegleMetierException : tiers inaccessible, fichier trop gros
    Task<DocumentTiers> AjouterAsync(CleTiers tiers, string nomFichier, byte[] contenu, CancellationToken ct = default);

    // RegleMetierException : tiers inaccessible, suppression interdite
    Task SupprimerAsync(CleTiers tiers, int id, CancellationToken ct = default);

    // Contenu d'un document pour l'ouvrir ; null s'il n'existe pas ou si son tiers n'est pas accessible
    Task<FichierDocument?> LireFichierAsync(int id, CancellationToken ct = default);
}

public sealed record DocumentTiers(int Id, string Nom, DateTime? Date);
// Tronque : plus de LimitesRecherche.Maximum documents, seuls les plus récents sont listés
public sealed record DocumentsTiers(IReadOnlyList<DocumentTiers> Documents, bool PeutSupprimer, bool Tronque);

internal sealed class DocumentsTiersService(
    DocumentsTiersDb2 donnees, ComplementsDevisDb2 droits, ITiers tiers, IUtilisateurCourant utilisateur) : IDocumentsTiers
{
    public async Task<DocumentsTiers?> LireAsync(CleTiers cle, CancellationToken ct = default)
    {
        if (!await tiers.EstAccessibleAsync(cle, ct)) return null;
        var u = await utilisateur.ExigerAsync();
        var documents = await donnees.LireAsync(u.Societe, cle, ct);
        return new(documents.Lignes, await droits.PeutSupprimerDocumentsAsync(u.Profil, ct), documents.Tronque);
    }

    public async Task<DocumentTiers> AjouterAsync(CleTiers cle, string nomFichier, byte[] contenu, CancellationToken ct = default)
    {
        await ControlerAsync(cle, ct);
        if (contenu.LongLength > LimitesDocuments.TailleMaximum)
            throw new RegleMetierException($"La taille du fichier {nomFichier} est supérieure à 7 Mo.");
        var u = await utilisateur.ExigerAsync();
        var (nom, extension) = ComplementsDevisService.NomDocument(nomFichier);
        return await donnees.AjouterAsync(u.Societe, cle, nom, extension, contenu, ct);
    }

    public async Task SupprimerAsync(CleTiers cle, int id, CancellationToken ct = default)
    {
        await ControlerAsync(cle, ct);
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PeutSupprimerDocumentsAsync(u.Profil, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à supprimer des documents.");
        await donnees.SupprimerAsync(u.Societe, cle, id, ct);
    }

    public async Task<FichierDocument?> LireFichierAsync(int id, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (await donnees.LireFichierAsync(u.Societe, id, ct) is not { } f) return null;
        return await tiers.EstAccessibleAsync(f.Tiers, ct) ? new FichierDocument(f.Nom, f.Contenu) : null;
    }

    private async Task ControlerAsync(CleTiers cle, CancellationToken ct)
    {
        if (!await tiers.EstAccessibleAsync(cle, ct))
            throw new RegleMetierException($"Le {cle} n'existe pas ou ne vous est pas accessible.");
    }
}

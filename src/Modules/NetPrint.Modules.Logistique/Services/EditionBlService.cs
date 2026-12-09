using NetPrint.Modules.Logistique.Contrats;
using NetPrint.Noyau.Droits;
using NetPrint.Modules.Logistique.Donnees;
using NetPrint.Modules.Logistique.Impressions;
using NetPrint.Noyau.Societes;
using NetPrint.Socle;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Session;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace NetPrint.Modules.Logistique.Services;

// =====================================================================
// Édition du BL (EXP010S option 6 → EXP030 → EXP035P2) : périmètre de la consultation, données, modèle, PDF.
// Pas de droit PRT000P1 (EXP010S n'en contrôle pas pour éditer). Produire le PDF n'écrit rien (il peut être rouvert,
// préchargé…) ; la marque « édité » d'EXP009, seule écriture du RPG, est posée par l'action « Imprimer » de l'écran.
// Un représentant limité n'imprime que les éléments de ses dossiers, sans les totaux du BL, et ne le marque pas édité.
// =====================================================================
internal sealed class EditionBlService(EditionBlDb2 donnees, ISocietes societes, IUtilisateurCourant utilisateur, IDroits droits,
    Microsoft.Extensions.Logging.ILogger<EditionBlService> journal) : IEditionBl
{
    public async Task<DocumentGenere> EditerAsync(int numeroBl, bool apercu, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lues = await LireAsync(u, numeroBl, ct);
        var societe = await societes.LireIdentiteAsync(u.Societe, lues.Entete.Enseigne, DocumentBl.TypeLogo, ct);
        // Rendu hors du fil de l'écran (comme l'ARC)
        return await Task.Run(() => DocumentsPdf.Generer($"BL {numeroBl}.pdf", new DocumentBl(BonLivraison.Construire(lues), societe, apercu)), ct);
    }

    public async Task<IReadOnlyList<DocumentGenere>> DocumentsJointsAsync(int numeroBl, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lues = await LireAsync(u, numeroBl, ct);
        var (certificat, colisage) = await JointsAsync(u, lues, apercu: false, ct);
        var documents = new List<DocumentGenere>();
        if (certificat is not null)
            documents.Add(await Task.Run(() => DocumentsPdf.Generer($"Certificat de conformité BL {numeroBl}.pdf", certificat), ct));
        if (colisage is not null)
            documents.Add(await Task.Run(() => DocumentsPdf.Generer($"Liste de colisage BL {numeroBl}.pdf", colisage), ct));
        return documents;
    }

    public async Task<DocumentGenere> ImprimerAsync(int numeroBl, bool apercu, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lues = await LireAsync(u, numeroBl, ct);
        var societe = await societes.LireIdentiteAsync(u.Societe, lues.Entete.Enseigne, DocumentBl.TypeLogo, ct);
        // Un document joint illisible n'empêche pas d'imprimer le BL (signalé dans les journaux techniques)
        (IDocument? Certificat, IDocument? Colisage) joints = (null, null);
        try { joints = await JointsAsync(u, lues, apercu, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(journal, ex, "BL {Bl} imprimé sans ses documents joints", numeroBl);
        }
        var (certificat, colisage) = joints;
        IDocument bl = new DocumentBl(BonLivraison.Construire(lues), societe, apercu);
        var documents = new[] { bl, certificat, colisage }.OfType<IDocument>().ToArray();
        return await Task.Run(() =>
        {
            DocumentsPdf.Initialiser();
            var contenu = documents.Length == 1 ? bl.GeneratePdf() : QuestPDF.Fluent.Document.Merge(documents).UseOriginalPageNumbers().GeneratePdf();
            return new DocumentGenere($"BL {numeroBl}.pdf", contenu);
        }, ct);
    }

    // Documents joints (un représentant limité, qui ne voit qu'une partie du BL, n'en a pas)
    private async Task<(IDocument? Certificat, IDocument? Colisage)> JointsAsync(UtilisateurConnecte u, DonneesEditionBl lues, bool apercu,
        CancellationToken ct)
    {
        if (lues.Partiel) return (null, null);
        var numeroBl = lues.Entete.NumeroBl;
        if (await donnees.LireOptionsJointsAsync(u.Societe, numeroBl, ct) is not { } o) return (null, null);
        IDocument? certificat = null, colisage = null;
        if (DocumentsJointsBl.AvecCertificat(o)
            && DocumentsJointsBl.Certificat(numeroBl, o, await donnees.LireCertificatAsync(u.Societe, numeroBl, ct)) is { } mc)
            certificat = new DocumentCertificatConformite(mc,
                await societes.LireIdentiteAsync(u.Societe, lues.Entete.Enseigne, DocumentCertificatConformite.TypeLogo, ct), apercu);
        if (DocumentsJointsBl.AvecColisage(o) && await donnees.LireColisageAsync(u.Societe, numeroBl, ct) is { } lu
            && DocumentsJointsBl.Colisage(o, lu.Entete, lu.Lignes) is { } ml)
        {
            // Fournisseur : l'identité de la société (ou de son enseigne), comme sur le BL
            if (await societes.LireIdentiteAsync(u.Societe, lues.Entete.Enseigne, DocumentBl.TypeLogo, ct) is { } s)
                ml = ml with
                {
                    Entete = ml.Entete with
                    {
                        Fournisseur = [.. new[] { s.RaisonSociale, s.Rue1, s.Rue2, $"{s.CodePostal} {s.Ville}".Trim() }.Where(x => x.Trim() != "")],
                    },
                };
            colisage = new DocumentListeColisage(ml, apercu);
        }
        return (certificat, colisage);
    }

    public async Task MarquerEditeAsync(int numeroBl, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if ((await LireAsync(u, numeroBl, ct)).Partiel)
            throw new RegleMetierException("Vous ne voyez qu'une partie de ce BL : il n'est pas marqué édité.");
        await donnees.MarquerEditeAsync(u.Societe, numeroBl, DateOnly.FromDateTime(DateTime.Today), ct);
    }

    public async Task<bool> CompletAsync(int numeroBl, CancellationToken ct = default) =>
        !(await LireAsync(await utilisateur.ExigerAsync(), numeroBl, ct)).Partiel;

    private async Task<DonneesEditionBl> LireAsync(UtilisateurConnecte u, int numeroBl, CancellationToken ct) =>
        await donnees.LireAsync(u.Societe, await droits.RepresentantBlAsync(ct), numeroBl, ct)
            ?? throw new RegleMetierException($"Le BL {numeroBl} n'existe pas ou ne vous est pas accessible.");
}

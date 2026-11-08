using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Noyau.Articles;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Annexes d'un article, en lecture (GestionArticles) : tarifs quantités (FEN_TarifQte, SPF020E / SPF020D, R15), références
// client (FEN_Refclient, SPF022), textes par langue (Fen_TexteMultiLangue, SPF021), nomenclature et utilisations comme
// composant (FEN_Nomenclature, SPFNOM, R17), comptabilisation par enseigne (FEN_Comptabilisation, SPF016, R18),
// CA sur trois ans (FEN_CAArticle, FAC072), lignes de commande (FEN_Commandes, NEG100), documents (SPF018).
// Périmètre représentant (B000F.ILIMIT, appliqué ici comme pour les clients) : un profil limité ne voit que les tarifs, références,
// commandes et ventes de ses clients, et les documents d'un article sans client ou de l'un de ses clients.
// =====================================================================
public interface IAnnexesArticle
{
    // null si l'article n'existe pas
    Task<AnnexesArticle?> LireAsync(string article, string indice, CancellationToken ct = default);

    // Année choisie et les deux précédentes (factures moins avoirs FAC072)
    Task<ChiffreAffairesClient> LireChiffreAffairesAsync(string article, string indice, int annee, CancellationToken ct = default);

    // Contenu d'un document de l'article (SPF018) ; null s'il n'existe pas
    Task<FichierDocument?> LireDocumentAsync(int id, CancellationToken ct = default);
}

public sealed record AnnexesArticle(
    IReadOnlyList<TarifQuantites> Tarifs, IReadOnlyList<ReferenceClientArticle> ReferencesClient, IReadOnlyList<TexteLangue> Textes,
    IReadOnlyList<ComposantArticle> Composants, IReadOnlyList<ComposantArticle> UtiliseDans, IReadOnlyList<ComptabilisationArticle> Comptabilisation,
    IReadOnlyList<CommandeArticle> Commandes, IReadOnlyList<DocumentArticle> Documents,
    bool Tronque);   // une liste a été coupée au garde-fou (LimitesRecherche.Maximum)

// Tarif quantités d'un client à une date d'application (SPF020E) et ses tranches (SPF020D)
public sealed record TarifQuantites(CodeTiers Client, DateOnly? Application, string Commentaire, IReadOnlyList<TrancheTarif> Tranches);
public sealed record TrancheTarif(int Minimum, int Maximum, decimal PrixVente, decimal PrixRevient, string Unite, string Devis);

public sealed record ReferenceClientArticle(CodeTiers Client, string Reference);
public sealed record TexteLangue(string Langue, string Designation, IReadOnlyList<string> Description);
public sealed record ComposantArticle(string Article, string Indice, string Designation, int Quantite, string Observation);
public sealed record ComptabilisationArticle(string Enseigne, string LigneVente, int Compte);

// Ligne de commande de l'article (regroupée par commande et prix, comme FEN_Commandes)
public sealed record CommandeArticle(DateOnly? Date, int Numero, string Cle, string ReferenceClient, string Client, long Quantite, string Prix);

public sealed record DocumentArticle(int Id, string Nom, DateTime? Date);

internal sealed class AnnexesArticleService(AnnexesArticleDb2 donnees, ITiers tiers, IUtilisateurCourant utilisateur) : IAnnexesArticle
{
    public async Task<AnnexesArticle?> LireAsync(string article, string indice, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await donnees.LireAsync(u.Societe, Code(article), Code(indice), await tiers.RepresentantImposeAsync(ct), ct);
    }

    public async Task<ChiffreAffairesClient> LireChiffreAffairesAsync(string article, string indice, int annee, CancellationToken ct = default)
    {
        if (annee is < 1990 or > 2100) throw new RegleMetierException("L'année doit être comprise entre 1990 et 2100.");
        var u = await utilisateur.ExigerAsync();
        var impose = await tiers.RepresentantImposeAsync(ct);
        return new(annee, await donnees.LireChiffreAffairesAsync(u.Societe, Code(article), Code(indice), annee - 2, annee, impose, ct));
    }

    public async Task<FichierDocument?> LireDocumentAsync(int id, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (await donnees.LireDocumentAsync(u.Societe, id, ct) is not { } f) return null;
        // Document d'un article d'un client : ce client doit entrer dans le périmètre de l'utilisateur
        if (f.Client is { } c && !await tiers.EstAccessibleAsync(c, ct)) return null;
        return new FichierDocument(f.Nom, f.Contenu);
    }

    private static string Code(string x) => CodesArticle.Normaliser(x);

    // Prix d'une ligne de commande (FEN_Commandes) : prix saisi et unité, sinon ligne gratuite ou prix à définir
    internal static string Prix(decimal prix, string unite, bool gratuite, bool aDefinir) =>
        prix != 0 ? $"{prix:N2} {unite}".Trim() : gratuite ? "Ligne gratuite" : aDefinir ? "Prix à définir" : "";
}

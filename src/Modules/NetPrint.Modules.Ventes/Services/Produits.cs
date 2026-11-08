using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Produits (n° produit / modèle, projet WinDev Produits : FEN_GestionProduits, FEN_SaisieProduit) : recherche, fiche commerciale
// MOD010, tarifs quantités (MOD090E / MOD090D, 1ʳᵉ source de la cascade de prix de CTL520), prix devis (MOD080), indices (MOD060),
// articles du produit (SPF010.AMODEL), documents (MODDOC). La partie fabrication (MOD020, MOD071, MOD031) relève de Production.
// Périmètre représentant (B000F.ILIMIT) : un profil limité ne voit que les produits et tarifs de ses clients.
// =====================================================================
public interface IProduits
{
    // RegleMetierException si aucun critère
    Task<ResultatRecherche<ProduitResume>> RechercherAsync(CriteresProduits criteres, CancellationToken ct = default);

    // null si le produit n'existe pas ou n'est pas accessible
    Task<FicheProduit?> LireAsync(int numero, CancellationToken ct = default);

    Task<AnnexesProduit?> LireAnnexesAsync(int numero, CancellationToken ct = default);

    Task<FichierDocument?> LireDocumentAsync(int id, CancellationToken ct = default);
}

public sealed class CriteresProduits
{
    public int? Numero { get; set; }
    public int? CompteGeneral { get; set; }
    public int? CompteClient { get; set; }
    // Chaque mot dans la désignation 1 ou 2 ; « mot* » : commence par
    public string Designation { get; set; } = "";
    // Référence imprimée d'un article du produit : début, ou « *texte » contient
    public string ReferenceImprimee { get; set; } = "";
    public string Article { get; set; } = "";
    public string ReferenceColorimetrie { get; set; } = "";
    public string Categorie { get; set; } = "";
    public string SousCategorie { get; set; } = "";
    public decimal? LargeurFini { get; set; }
    public decimal? HauteurFini { get; set; }
    public decimal? LargeurOuvert { get; set; }
    public decimal? HauteurOuvert { get; set; }
    public string Fabricant { get; set; } = "";
    public string Sorte { get; set; } = "";           // papier du 1ᵉʳ élément (MOD020)
    public string SousSorte { get; set; } = "";
    public int? Outil { get; set; }
    public bool AvecClotures { get; set; }

    public CriteresProduits Copier() => (CriteresProduits)MemberwiseClone();
}

public sealed record ProduitResume(
    int Numero, string Indice, CodeTiers Client, string FormatFini, string FormatOuvert, string Designation, CodeTiers Categorie,
    CodeTiers SousCategorie, string Fabricant, string Sorte, int NombreDocuments, bool Cloture);

public sealed record FicheProduit(
    int Numero, string Indice, CodeTiers Client, CodeTiers Categorie, CodeTiers SousCategorie, string Designation1, string Designation2,
    DateOnly? DateDossier, string FormatFini, string FormatOuvert, string Unite, int CahiersFeuillets, int ExemplairesLiasse,
    string BandesCaroll, CodeTiers SensEnroulement, int Devis, int Version, int Hypothese, string FicheSpecification,
    DateOnly? SpecificationEnvoyee, DateOnly? SpecificationValidee, string CommentaireSpecification, string ModeleEtiquette,
    CodeTiers Fabricant, string Profil, int NombreEvenements, bool Cloture);

public sealed record AnnexesProduit(
    IReadOnlyList<TarifProduit> Tarifs, IReadOnlyList<PrixDevisProduit> PrixDevis, IReadOnlyList<IndiceProduit> Indices,
    IReadOnlyList<ArticleProduit> Articles, IReadOnlyList<DocumentArticle> Documents, bool Tronque);

// Tarif quantités (R9) : client (vide = tarif général du produit), date, commentaire, prorata de surface, tranches
public sealed record TarifProduit(CodeTiers Client, DateOnly? Application, string Commentaire, bool ProrataSurface, IReadOnlyList<TrancheTarif> Tranches);

// Prix devis (R11) : date 99999999 = tarif général
public sealed record PrixDevisProduit(int Ligne, DateOnly? Date, bool TarifGeneral, string Devis, long Quantite, int NombreReferences, decimal Prix,
    string Unite, string Observation);

public sealed record IndiceProduit(string Indice, DateOnly? Date, string Observation);
public sealed record ArticleProduit(string Article, string Indice, string Designation, string ReferenceImprimee, string Statut);

internal sealed class ProduitsService(ProduitsDb2 donnees, ITiers tiers, IUtilisateurCourant utilisateur) : IProduits
{
    public async Task<ResultatRecherche<ProduitResume>> RechercherAsync(CriteresProduits criteres, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var c = Normaliser(criteres);
        Controler(c);
        var impose = await tiers.RepresentantImposeAsync(ct);
        if (impose == 0) return new([], false);
        return await donnees.RechercherAsync(u.Societe, c, impose, ct);
    }

    public async Task<FicheProduit?> LireAsync(int numero, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var fiche = await donnees.LireAsync(u.Societe, numero, ct);
        return fiche is not null && await AccessibleAsync(fiche.Client, await tiers.RepresentantImposeAsync(ct), ct) ? fiche : null;
    }

    public async Task<AnnexesProduit?> LireAnnexesAsync(int numero, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var impose = await tiers.RepresentantImposeAsync(ct);
        if (await donnees.LireClientAsync(u.Societe, numero, ct) is not { } client || !await AccessibleAsync(client, impose, ct)) return null;
        return await donnees.LireAnnexesAsync(u.Societe, numero, impose, ct);
    }

    public async Task<FichierDocument?> LireDocumentAsync(int id, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (await donnees.LireDocumentAsync(u.Societe, id, ct) is not { } d) return null;
        if (await donnees.LireClientAsync(u.Societe, d.Produit, ct) is not { } client
            || !await AccessibleAsync(client, await tiers.RepresentantImposeAsync(ct), ct)) return null;
        return new FichierDocument(d.Nom, d.Contenu);
    }

    // Sans représentant imposé, tout produit est accessible (même si son client n'existe plus) ; sinon, un produit sans client
    // l'est, un produit d'un client seulement si ce client est dans le périmètre
    private async Task<bool> AccessibleAsync(CodeTiers client, int? impose, CancellationToken ct) =>
        impose is null || client == CodeTiers.Vide || await tiers.EstAccessibleAsync(CleClient(client), ct);

    private static CleTiers CleClient(CodeTiers client)
    {
        var codes = client.Code.Split(' ');
        return CleTiers.Client(int.Parse(codes[0]), int.Parse(codes[1]));
    }

    internal static CriteresProduits Normaliser(CriteresProduits criteres)
    {
        var c = criteres.Copier();
        static string Code(string x) => x.Trim().ToUpperInvariant();
        static string Debut(string x) => Code(x).Trim('*') == "" ? "" : Code(x);
        (c.Designation, c.ReferenceImprimee, c.Article, c.ReferenceColorimetrie) =
            (c.Designation.Trim(), Debut(c.ReferenceImprimee), Code(c.Article), c.ReferenceColorimetrie.Trim());
        (c.Categorie, c.SousCategorie, c.Fabricant, c.Sorte, c.SousSorte) =
            (Code(c.Categorie), Code(c.SousCategorie), Code(c.Fabricant), Code(c.Sorte), Code(c.SousSorte));
        return c;
    }

    // Au moins un critère (charte : rien n'est chargé sans critère ; le WinDev chargeait tout) ; sous-catégorie avec sa catégorie
    internal static void Controler(CriteresProduits c)
    {
        var aucun = c.Numero is null or 0 && c.CompteGeneral is null or 0 && c.CompteClient is null or 0 && !ProduitsDb2.MotsDesignation(c.Designation).Any()
            && c.ReferenceImprimee == "" && c.Article == "" && c.ReferenceColorimetrie == "" && c.Categorie == "" && c.SousCategorie == ""
            && c.LargeurFini is null or 0 && c.HauteurFini is null or 0 && c.LargeurOuvert is null or 0 && c.HauteurOuvert is null or 0
            && c.Fabricant == "" && c.Sorte == "" && c.SousSorte == "" && c.Outil is null or 0;
        if (aucun) throw new RegleMetierException("Au moins un critère de recherche doit être renseigné.");
        if (c.SousCategorie != "" && c.Categorie == "") throw new RegleMetierException("La catégorie doit être renseignée.");
        if (c.CompteClient is > 0 && c.CompteGeneral is null or 0) throw new RegleMetierException("Le compte général du client doit être renseigné.");
    }
}

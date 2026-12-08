using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;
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

    Task<DroitsProduit> DroitsAsync(CancellationToken ct = default);

    // Saisie initialisée avec le produit ; null s'il n'existe pas ou n'est pas accessible ; RegleMetierException s'il est clôturé
    Task<ModificationProduit?> PreparerModificationAsync(int numero, CancellationToken ct = default);

    // RegleMetierException : droit refusé, saisie incorrecte, produit modifié entre-temps par un autre poste
    Task ModifierAsync(ModificationProduit modification, CancellationToken ct = default);

    // Clôture logique MTAG = '*' (R14) et réactivation
    Task CloturerAsync(int numero, CancellationToken ct = default);
    Task ReactiverAsync(int numero, CancellationToken ct = default);

    // Saisie d'un tarif quantités (FEN_TarifQte) : cle null = création (client du produit, date du jour) ; copie = nouveau tarif
    // repris d'un existant (date du jour). null si le produit ou le tarif n'existe pas ou n'est pas accessible ; RegleMetierException
    // si le produit est clôturé
    Task<SaisieTarifProduit?> PreparerTarifAsync(int produit, CleTarifProduit? cle, bool copie, CancellationToken ct = default);

    // En-tête et tranches en une transaction ; RegleMetierException : droit refusé, saisie incorrecte, tarif existant (création),
    // tarif modifié entre-temps par un autre poste (modification)
    Task EnregistrerTarifAsync(SaisieTarifProduit saisie, CancellationToken ct = default);

    Task SupprimerTarifAsync(int produit, CleTarifProduit cle, CancellationToken ct = default);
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
public sealed record TarifProduit(CleTarifProduit Cle, CodeTiers Client, DateOnly? Application, string Commentaire, bool ProrataSurface, IReadOnlyList<TrancheTarif> Tranches);

// Prix devis (R11) : date 99999999 = tarif général
public sealed record PrixDevisProduit(int Ligne, DateOnly? Date, bool TarifGeneral, string Devis, long Quantite, int NombreReferences, decimal Prix,
    string Unite, string Observation);

public sealed record IndiceProduit(string Indice, DateOnly? Date, string Observation);
public sealed record ArticleProduit(string Article, string Indice, string Designation, string ReferenceImprimee, string Statut);

internal sealed class ProduitsService(ProduitsDb2 donnees, ITiers tiers, IUtilisateurCourant utilisateur, IDroits droits) : IProduits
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

    public async Task<DroitsProduit> DroitsAsync(CancellationToken ct = default)
    {
        // Une seule lecture pour griser les boutons de l'écran
        var permis = await droits.DroitsAsync([DroitsVentesCatalogue.ModifierProduits, DroitsVentesCatalogue.CloturerProduits], ct);
        return new DroitsProduit(
            Modification: permis.Contains(DroitsVentesCatalogue.ModifierProduits),
            Cloture: permis.Contains(DroitsVentesCatalogue.CloturerProduits));
    }

    public async Task<ModificationProduit?> PreparerModificationAsync(int numero, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await AccessiblePourEcrireAsync(u.Societe, numero, ct)) return null;
        if (await donnees.PreparerModificationAsync(u.Societe, numero, ct) is not var (saisie, cloture)) return null;
        if (cloture) throw new RegleMetierException("Modification impossible, le produit est clôturé.");
        return saisie;
    }

    public async Task ModifierAsync(ModificationProduit m, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await droits.ExigerAsync(DroitsVentesCatalogue.ModifierProduits, "Vous ne pouvez pas modifier les produits.", ct);
        if (!await AccessiblePourEcrireAsync(u.Societe, m.Numero, ct)) throw new RegleMetierException("Ce produit ne vous est pas accessible.");
        NormaliserSaisie(m);
        var modifiees = ProduitsDb2.ZonesModifiees(m);
        var colonnes = modifiees.Select(z => z.Colonne).ToHashSet();
        ControlerSaisie(m, colonnes);
        if (await donnees.ControlerReferencesAsync(u.Societe, m, colonnes, ct) is { } erreur) throw new RegleMetierException(erreur);
        // R6 : une nouvelle catégorie doit avoir la même nature de fabrication que l'ancienne
        var ancienne = Convert.ToString(m.Origine.GetValueOrDefault("MCAT"))?.Trim() ?? "";
        if (colonnes.Contains("MCAT") && ancienne != ""
            && await donnees.NatureFabricationAsync(u.Societe, ancienne, ct) != await donnees.NatureFabricationAsync(u.Societe, m.Categorie, ct))
            throw new RegleMetierException("La nature de fabrication est différente de l'ancienne catégorie.");
        // Un représentant limité ne peut pas rattacher le produit au client d'un autre représentant
        if ((colonnes.Contains("MGEN") || colonnes.Contains("MCLI")) && await tiers.RepresentantImposeAsync(ct) is not null
            && !await tiers.EstAccessibleAsync(CleTiers.Client(m.CompteGeneral ?? 0, m.CompteClient ?? 0), ct))
            throw new RegleMetierException("Ce client ne vous est pas accessible.");
        if (!await donnees.ModifierAsync(u.Societe, m, modifiees, ct))
            throw new RegleMetierException("Le produit a été modifié (ou clôturé) par un autre poste depuis son ouverture : rouvrez-le pour voir ses valeurs actuelles.");
    }

    public Task CloturerAsync(int numero, CancellationToken ct = default) => ChangerEtatAsync(numero, cloturer: true, ct);
    public Task ReactiverAsync(int numero, CancellationToken ct = default) => ChangerEtatAsync(numero, cloturer: false, ct);

    private async Task ChangerEtatAsync(int numero, bool cloturer, CancellationToken ct)
    {
        var u = await utilisateur.ExigerAsync();
        // Clôturer = droit de clôturer ; réactiver = droit de modifier
        if (cloturer) await droits.ExigerAsync(DroitsVentesCatalogue.CloturerProduits, "Vous ne pouvez pas clôturer les produits.", ct);
        else await droits.ExigerAsync(DroitsVentesCatalogue.ModifierProduits, "Vous ne pouvez pas modifier les produits.", ct);
        if (!await AccessiblePourEcrireAsync(u.Societe, numero, ct)) throw new RegleMetierException("Ce produit ne vous est pas accessible.");
        if (!await donnees.ChangerEtatAsync(u.Societe, numero, cloturer, ct))
            throw new RegleMetierException(cloturer ? "Le produit n'existe pas ou est déjà clôturé." : "Le produit n'existe pas ou n'est pas clôturé.");
    }

    public async Task<SaisieTarifProduit?> PreparerTarifAsync(int produit, CleTarifProduit? cle, bool copie, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var impose = await tiers.RepresentantImposeAsync(ct);
        if (await donnees.LireAsync(u.Societe, produit, ct) is not { } fiche || !await AccessibleAsync(fiche.Client, impose, ct)) return null;
        if (fiche.Cloture) throw new RegleMetierException("Modification impossible, le produit est clôturé.");
        var unites = await donnees.UnitesTarifAsync(u.Societe, ct);
        var aujourdhui = DateOnly.FromDateTime(DateTime.Today);
        if (cle is null)
        {
            var client = fiche.Client == CodeTiers.Vide ? null : CleClient(fiche.Client);
            return new SaisieTarifProduit
            {
                Produit = produit, DesignationProduit = fiche.Designation1, CompteGeneral = client?.CompteGeneral, CompteClient = client?.CompteClient,
                Application = aujourdhui, Tranches = [new()], Unites = unites,
            };
        }
        if (!await TarifAccessibleAsync(cle, impose, ct) || await donnees.LireTarifAsync(u.Societe, produit, cle, ct) is not { } origine) return null;
        return new SaisieTarifProduit
        {
            Produit = produit, DesignationProduit = fiche.Designation1,
            CompteGeneral = cle.CompteGeneral == 0 ? null : cle.CompteGeneral, CompteClient = cle.CompteClient == 0 ? null : cle.CompteClient,
            Application = copie ? aujourdhui : BaseDb2.DateAAAAMMJJ(cle.Date), Commentaire = origine.Commentaire.Trim(), ProrataSurface = origine.Prorata == "O",
            Tranches = [.. origine.Tranches.Select(t => new SaisieTranche
            {
                Minimum = t.Minimum, Maximum = t.Maximum, PrixVente = t.PrixVente, PrixRevient = t.PrixRevient == 0 ? null : t.PrixRevient, Unite = t.Unite,
                Devis = t.Devis == 0 ? null : t.Devis, Version = t.Version, Hypothese = t.Hypothese,
            })],
            Unites = unites, Origine = copie ? null : origine,
        };
    }

    public async Task EnregistrerTarifAsync(SaisieTarifProduit s, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var impose = await tiers.RepresentantImposeAsync(ct);
        await ExigerTarifModifiableAsync(u.Societe, s.Produit, impose, ct);
        var tranches = ReglesTarifProduit.Controler(s);
        var cle = s.Origine?.Cle ?? new CleTarifProduit(s.CompteGeneral ?? 0, s.CompteClient ?? 0, BaseDb2.AAAAMMJJ(s.Application!.Value));
        if (!await TarifAccessibleAsync(cle, impose, ct)) throw new RegleMetierException("Ce client ne vous est pas accessible.");
        // Références contrôlées pour le client d'un nouveau tarif et pour les tranches nouvelles ou changées
        var nouvelles = s.Origine is { } o ? [.. tranches.Where(t => !o.Tranches.Contains(t))] : tranches;
        if (await donnees.ControlerReferencesTarifAsync(u.Societe, cle, s.Origine is null, nouvelles, ct) is { } erreur) throw new RegleMetierException(erreur);
        var resultat = s.Origine is { } origine
            ? await donnees.ModifierTarifAsync(u.Societe, s.Produit, origine, s.Commentaire, s.ProrataSurface, ProduitsDb2.Trier(tranches), ct)
            : await donnees.CreerTarifAsync(u.Societe, s.Produit, cle, s.Commentaire, s.ProrataSurface, tranches, ct);
        switch (resultat)
        {
            case ProduitsDb2.ResultatTarif.ProduitCloture: throw new RegleMetierException("Modification impossible, le produit est clôturé.");
            case ProduitsDb2.ResultatTarif.Existe: throw new RegleMetierException("Ce tarif existe déjà.");
            case ProduitsDb2.ResultatTarif.Modifie:
                throw new RegleMetierException("Le tarif a été modifié (ou supprimé) par un autre poste depuis son ouverture : rouvrez-le pour voir ses valeurs actuelles.");
        }
    }

    public async Task SupprimerTarifAsync(int produit, CleTarifProduit cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var impose = await tiers.RepresentantImposeAsync(ct);
        await ExigerTarifModifiableAsync(u.Societe, produit, impose, ct);
        if (!await TarifAccessibleAsync(cle, impose, ct)) throw new RegleMetierException("Ce client ne vous est pas accessible.");
        switch (await donnees.SupprimerTarifAsync(u.Societe, produit, cle, ct))
        {
            case null: throw new RegleMetierException("Ce tarif n'existe plus.");
            case ProduitsDb2.ResultatTarif.ProduitCloture: throw new RegleMetierException("Modification impossible, le produit est clôturé.");
        }
    }

    // Les tarifs se saisissent depuis la fiche en modification (FEN_SaisieProduit) : droit de modification MOD500 (R16)
    private async Task ExigerTarifModifiableAsync(int societe, int produit, int? impose, CancellationToken ct)
    {
        await droits.ExigerAsync(DroitsVentesCatalogue.ModifierProduits, "Vous ne pouvez pas modifier les produits.", ct);
        if (await donnees.LireClientAsync(societe, produit, ct) is not { } client || !await AccessibleAsync(client, impose, ct)) throw new RegleMetierException("Ce produit ne vous est pas accessible.");
    }

    // Tarif général (client 0) ou tarif d'un client du périmètre du représentant imposé
    private async Task<bool> TarifAccessibleAsync(CleTarifProduit cle, int? impose, CancellationToken ct) =>
        impose is null || cle.CompteClient == 0 || await tiers.EstAccessibleAsync(CleTiers.Client(cle.CompteGeneral, cle.CompteClient), ct);

    private async Task<bool> AccessiblePourEcrireAsync(int societe, int numero, CancellationToken ct) =>
        await donnees.LireClientAsync(societe, numero, ct) is { } client && await AccessibleAsync(client, await tiers.RepresentantImposeAsync(ct), ct);

    internal static void NormaliserSaisie(ModificationProduit m)
    {
        static string Code(string x) => x.Trim().ToUpperInvariant();
        (m.Categorie, m.SousCategorie, m.Unite, m.SensEnroulement, m.Fabricant) =
            (Code(m.Categorie), Code(m.SousCategorie), Code(m.Unite), Code(m.SensEnroulement), Code(m.Fabricant));
        (m.Designation1, m.Designation2, m.FicheSpecification, m.CommentaireSpecification, m.ModeleEtiquette) =
            (m.Designation1.Trim(), m.Designation2.Trim(), m.FicheSpecification.Trim(), m.CommentaireSpecification.Trim(), m.ModeleEtiquette.Trim());
    }

    // FEN_SaisieProduit.Controle : client, catégorie, sous-catégorie et désignation 1 obligatoires (R3), devis complet (R4), et tailles
    // des zones MOD010. Seules les zones changées sont contrôlées : un produit ancien dont une zone non touchée ne respecte pas une
    // règle reste enregistrable.
    internal static void ControlerSaisie(ModificationProduit m, ISet<string> modifiees)
    {
        bool Change(params string[] zones) => zones.Any(modifiees.Contains);
        if (Change("MGEN") && m.CompteGeneral is null or 0) throw new RegleMetierException("Le compte général doit être renseigné.");
        if (Change("MCLI") && m.CompteClient is null or 0) throw new RegleMetierException("Le compte client doit être renseigné.");
        if (Change("MCAT") && m.Categorie == "") throw new RegleMetierException("La catégorie doit être renseignée.");
        if (Change("MSCAT") && m.SousCategorie == "") throw new RegleMetierException("La sous-catégorie doit être renseignée.");
        if (Change("MDES1") && m.Designation1 == "") throw new RegleMetierException("La désignation 1 doit être renseignée.");
        if (Change("MDEV", "MVERS", "MHYP") && m.Devis is null or 0 && (m.Version != 0 || m.Hypothese != 0))
            throw new RegleMetierException("Le n° de devis doit être renseigné.");
        if (Change("MCODHT") && m.Unite is not ("M" or "P")) throw new RegleMetierException("L'unité du format doit être M (millimètres) ou P (pouces).");
        if (Change("MDEV", "MVERS", "MHYP") && (m.Devis is < 0 or > 99999 || m.Version is < 0 or > 9 || m.Hypothese is < 0 or > 9))
            throw new RegleMetierException("Le devis d'origine est incorrect (n° sur 5 chiffres, version et hypothèse de 0 à 9).");
        // Formats NUMERIC(6, 2) : 0 à 9 999,99, deux décimales au plus
        foreach (var (valeur, colonne) in new[] { (m.LargeurFini, "MLRFF"), (m.HauteurFini, "MHAFF"), (m.TroisiemeCote, "M3CFF"),
                     (m.LargeurOuvert, "MLRFA"), (m.HauteurOuvert, "MHAFA") })
            if (Change(colonne) && (valeur < 0 || valeur > 9999.99m || decimal.Round(valeur, 2) != valeur))
                throw new RegleMetierException("Un format doit être compris entre 0 et 9 999,99 avec deux décimales au plus.");
        if (Change("MNCAH") && m.CahiersFeuillets is < 0 or > 99 || Change("MNEXL") && m.ExemplairesLiasse is < 0 or > 9999)
            throw new RegleMetierException("Les cahiers / feuillets (0 à 99) ou les exemplaires par liasse (0 à 9 999) sont incorrects.");
        foreach (var (texte, longueur, libelle) in new[]
                 {
                     (m.Designation1, 40, "La désignation 1"), (m.Designation2, 40, "La désignation 2"), (m.FicheSpecification, 20, "Le n° de fiche de spécification"),
                     (m.CommentaireSpecification, 20, "Le commentaire de spécification"), (m.ModeleEtiquette, 25, "Le modèle d'étiquette"),
                 })
            if (texte.Length > longueur) throw new RegleMetierException($"{libelle} ne peut dépasser {longueur} caractères.");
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

using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Dossiers de fabrication (lot P1) : liste des dossiers de types 1 et 2 de AB001 (reprise de DOS500S et des blocs « OF » et
// « Cdes simples » de HistoriqueDossiers) et fiche d'un dossier en lecture (DOS510 : chapitres de la société lus dans DOS005 ;
// FEN_OF de HistoriqueDossiers). Les commandes (types 3 et 4) ont leur propre liste dans Ventes (décision du 13/11).
// Vocabulaire du WinDev : type 1 = « commande simple » (fabrication pour un client, quantité et prix dans l'en-tête),
// type 2 = « OF » (une ligne AB0020 par article, chacune pour une commande ou pour le stock).
// Périmètre représentant : un profil limité (B000F.ILIMIT = 'O') ne voit que les dossiers de son code représentant.
// =====================================================================
public interface IConsultationDossiers
{
    // RegleMetierException : critères incohérents (période inversée, client incomplet)
    Task<ResultatRecherche<DossierResume>> RechercherAsync(CriteresDossiers criteres, CancellationToken ct = default);

    // null si le dossier n'existe pas, n'est pas un dossier de fabrication (type 1 ou 2) ou n'est pas accessible
    Task<FicheDossier?> LireAsync(int numero, string cle, CancellationToken ct = default);

    // Clés des dossiers de fabrication de ce n° (accès direct par n° sans la clé)
    Task<IReadOnlyList<DossierResume>> DossiersDuNumeroAsync(int numero, CancellationToken ct = default);

    // Représentant imposé à l'utilisateur (profil limité, critère grisé), sinon null
    Task<int?> RepresentantImposeAsync(CancellationToken ct = default);

    // Contenu d'un chapitre (code de ChapitreDossier), lu à l'ouverture de son onglet ; null si le dossier n'est pas accessible,
    // vide si le chapitre n'est pas encore repris
    Task<IReadOnlyList<TableauChapitre>?> LireChapitreAsync(int numero, string cle, string code, CancellationToken ct = default);
}

public enum TypeDossier { CommandeSimple = 1, Of = 2 }

public enum FiltreTypeDossier { Tous, CommandesSimples, Of }

public sealed class CriteresDossiers
{
    public int? Numero { get; set; }
    public string Cle { get; set; } = "";
    public FiltreTypeDossier Type { get; set; }
    public int? CompteGeneral { get; set; }
    public int? CompteClient { get; set; }
    public int? Devis { get; set; }
    public int? Modele { get; set; }
    // Commande servie par l'OF (AB0020 LADOSC)
    public int? Commande { get; set; }
    // Article fabriqué par l'OF (AB0020 LAART) ; jokers de HistoriqueDossiers : ABC*, *ABC, *ABC*
    public string Article { get; set; } = "";
    public string ReferenceCommande { get; set; } = "";
    public string ReferenceImprime { get; set; } = "";
    public string Designation { get; set; } = "";
    public string Fabricant { get; set; } = "";
    public int? Representant { get; set; }
    public DateOnly? Du { get; set; }
    public DateOnly? Au { get; set; }
    public DateOnly? LivraisonDu { get; set; }
    public DateOnly? LivraisonAu { get; set; }
    // Par défaut, les dossiers soldés (CCTAGS non blanc) ne sont pas listés, comme HistoriqueDossiers
    public bool AvecSoldes { get; set; }

    public CriteresDossiers Copier() => (CriteresDossiers)MemberwiseClone();
}

// Une ligne par dossier. Quantité fabriquée : en-tête (type 1) ou somme des articles AB0020 (type 2).
// PremiereCommande : plus petite commande servie par l'OF (vide pour le type 1 ou un OF pour le stock) ; NombreCommandes : commandes servies
public sealed record DossierResume(
    int Numero, string Cle, TypeDossier Type, int CompteGeneral, int CompteClient, string NomClient, string ReferenceCommande,
    string Designation, long Quantite, decimal QuantiteFabriquee, DateOnly? DateOuverture, DateOnly? DateLivraison, DateOnly? DateSolde,
    bool Solde, string Fabricant, int Representant, string NomRepresentant, int Devis, int Modele, string ReferenceImprime,
    int NombreArticles, CommandeOrigine? PremiereCommande, int NombreCommandes)
{
    public string Libelle => $"{Numero:00000}/{Cle}";
    public string LibelleType => AffichageDossiers.LibelleType(Type);
}

public sealed record FicheDossier(EnteteDossier Entete, IReadOnlyList<ArticleAFabriquer> Articles, IReadOnlyList<ChapitreDossier> Chapitres);

public sealed record EnteteDossier(
    int Numero, string Cle, TypeDossier Type, int CompteGeneral, int CompteClient, string NomClient,
    int CompteGeneralFacture, int CompteClientFacture, string NomClientFacture,
    string Designation1, string Designation2, string ReferenceCommande, string Interlocuteur,
    string Categorie, string LibelleCategorie, string SousCategorie, string LibelleSousCategorie,
    DateOnly? DateOuverture, DateOnly? DateEntreeCommande, DateOnly? DateLivraison, DateOnly? DateSolde, bool Solde,
    long Quantite, long QuantiteTolerance, decimal PourcentageTolerance, long QuantiteFabriquee, long QuantiteLivree, long QuantiteFacturee,
    decimal Prix, string Unite, int Devis, int VersionDevis, int HypotheseDevis, int Modele,
    CommandeOrigine? DossierMere, CommandeOrigine? DossierPrecedent,
    string Fabricant, int Representant, string NomRepresentant, string ReferenceImprime, bool BonATirer, bool BatMachine,
    string Norme, string Enseigne, string MachinePrincipale, decimal LargeurFini, decimal HauteurFini, string TypeProduction,
    string Profil, string TypeCoutDevis)
{
    public string Libelle => $"{Numero:00000}/{Cle}";
}

// Article à fabriquer d'un OF (AB0020) : en cours = lancé − fabriqué (0 si l'article est soldé, FEN_OF onglet Commandes) ;
// Commande : commande servie (null si l'article est fabriqué pour le stock, LATYPE = 'S')
public sealed record ArticleAFabriquer(
    int Ligne, string Article, string Indice, string Designation, string ReferenceImprime, long QuantiteLancee, decimal QuantiteFabriquee,
    long QuantiteAffectee, DateOnly? DateMiseADisposition, bool Solde, bool PourStock, int Depot, CommandeOrigine? Commande)
{
    public decimal EnCours => Solde ? 0 : Math.Max(0, QuantiteLancee - QuantiteFabriquee);
}

// Contenu d'un chapitre : tableau de valeurs déjà mises en forme (dates, quantités) ; Texte : lignes de texte (une colonne)
// affichées telles quelles
public sealed record TableauChapitre(string Titre, IReadOnlyList<ColonneTableau> Colonnes, IReadOnlyList<IReadOnlyList<string>> Lignes,
    bool Texte, string Vide);

public sealed record ColonneTableau(string Libelle, bool Nombre);

// Chapitre du dossier tel que la société le paramètre (DOS005 PDONnn / PDOLnn), dans l'ordre de DOS510.
// Code : programme du chapitre (DOS500, EXP040, DOS520…) ou « GAMME » pour la case sans programme (GammeDP2)
public sealed record ChapitreDossier(string Code, string Libelle);

public static class AffichageDossiers
{
    public static string LibelleType(TypeDossier type) => type == TypeDossier.Of ? "OF" : "Commande simple";

    // Chapitres hors périmètre (David, 13/11) : DOS590 charge machine, DOS597 cortège, DOSDIR Direct Planning V1
    internal static readonly HashSet<string> HorsPerimetre = ["DOS590", "DOS597", "DOSDIR"];
}

internal sealed class ConsultationDossiersService(ConsultationDossiersDb2 donnees, ChapitresDossierDb2 chapitres, ITiers tiers,
    IUtilisateurCourant utilisateur) : IConsultationDossiers
{
    public async Task<ResultatRecherche<DossierResume>> RechercherAsync(CriteresDossiers criteres, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var c = Normaliser(criteres);
        if (c.Du is { } du && c.Au is { } au && du > au) throw new RegleMetierException("La date de début est postérieure à la date de fin.");
        if (c.LivraisonDu is { } ldu && c.LivraisonAu is { } lau && ldu > lau)
            throw new RegleMetierException("La date de livraison de début est postérieure à celle de fin.");
        if (c.CompteClient is > 0 && c.CompteGeneral is not > 0) throw new RegleMetierException("Indiquez le compte général du client.");
        if (await tiers.RepresentantImposeAsync(ct) is { } impose) c.Representant = impose;
        return await donnees.RechercherAsync(u.Societe, c, ct);
    }

    public async Task<FicheDossier?> LireAsync(int numero, string cle, CancellationToken ct = default)
    {
        if (numero <= 0) return null;
        var u = await utilisateur.ExigerAsync();
        var impose = await tiers.RepresentantImposeAsync(ct);
        return await donnees.LireAsync(u.Societe, numero, CleLue(cle), impose, ct);
    }

    public async Task<IReadOnlyList<DossierResume>> DossiersDuNumeroAsync(int numero, CancellationToken ct = default)
    {
        if (numero <= 0) return [];
        var r = await RechercherAsync(new CriteresDossiers { Numero = numero, AvecSoldes = true }, ct);
        return r.Lignes;
    }

    public Task<int?> RepresentantImposeAsync(CancellationToken ct = default) => tiers.RepresentantImposeAsync(ct);

    public async Task<IReadOnlyList<TableauChapitre>?> LireChapitreAsync(int numero, string cle, string code, CancellationToken ct = default)
    {
        if (numero <= 0) return null;
        var c = (code ?? "").Trim().ToUpperInvariant();
        if (!ChapitresDossierDb2.EstLisible(c)) return [];   // pas encore repris : ni connexion ni contrôle
        var u = await utilisateur.ExigerAsync();
        var impose = await tiers.RepresentantImposeAsync(ct);
        return await chapitres.LireAsync(u.Societe, numero, CleLue(cle), c, impose, ct);
    }

    // « _ » dans l'adresse : clé à blanc (UrlsProduction.CleBlanche)
    private static string CleLue(string? cle)
    {
        var c = (cle ?? "").Trim().ToUpperInvariant();
        return c == UrlsProduction.CleBlanche ? "" : c;
    }

    internal static CriteresDossiers Normaliser(CriteresDossiers criteres)
    {
        var c = criteres.Copier();
        static string M(string? s) => (s ?? "").Trim().ToUpperInvariant();
        (c.Cle, c.Article, c.Fabricant) = (M(c.Cle), M(c.Article), M(c.Fabricant));
        (c.ReferenceCommande, c.ReferenceImprime, c.Designation) = (c.ReferenceCommande.Trim(), c.ReferenceImprime.Trim(), c.Designation.Trim());
        return c;
    }
}

// Liens croisés : OF qui servent une commande (fiche commande du module Ventes)
internal sealed class DossiersFabricationService(ConsultationDossiersDb2 donnees, ITiers tiers, IUtilisateurCourant utilisateur)
    : IDossiersFabrication
{
    // Représentant imposé : seulement ses OF ouverts, comme la liste et la fiche des dossiers
    public async Task<IReadOnlyList<OfServant>> OfsDeLaCommandeAsync(CommandeOrigine commande, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var impose = await tiers.RepresentantImposeAsync(ct);
        return await donnees.OfsDeLaCommandeAsync(u.Societe, commande.Numero, (commande.Cle ?? "").Trim().ToUpperInvariant(), impose, ct);
    }

    public async Task<EnteteFacturationDossier?> EnteteFacturationAsync(CommandeOrigine dossier, CancellationToken ct = default)
    {
        if (dossier.Numero <= 0) return null;
        var u = await utilisateur.ExigerAsync();
        var cle = (dossier.Cle ?? "").Trim().ToUpperInvariant();
        return await donnees.EnteteFacturationAsync(u.Societe, dossier.Numero, cle == UrlsProduction.CleBlanche ? "" : cle,
            await tiers.RepresentantImposeAsync(ct), ct);
    }
}

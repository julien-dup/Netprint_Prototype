using NetPrint.Noyau.Droits;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Tiers;

// =====================================================================
// Tiers unique (ConsultationClients) : recherche multicritère des clients (AA0003) et des prospects (AX00F), fiche
// d'identité d'un client. La vue commerciale (encours, CA, commandes…) est fournie par le module Ventes.
// Le périmètre représentant (portée du droit tiers.consulter, IDroits ; ex-B000F) est appliqué ici, côté serveur (le WinDev ne
// grisait que la zone).
// =====================================================================
public interface ITiers
{
    // RegleMetierException si aucun critère
    Task<ResultatRecherche<TiersResume>> RechercherAsync(CriteresTiers criteres, CancellationToken ct = default);

    // null si le client n'existe pas ou n'est pas dans le périmètre du représentant de l'utilisateur
    Task<FicheClient?> LireClientAsync(int compteGeneral, int compteClient, CancellationToken ct = default);

    // Représentant imposé à l'utilisateur (profil limité), sinon null
    Task<int?> RepresentantImposeAsync(CancellationToken ct = default);

    // Contacts, adresses, jours de livraison, textes BL et facture, historique des modifications ;
    // null si le client n'existe pas ou n'est pas dans le périmètre du représentant de l'utilisateur
    Task<DetailClient?> LireDetailClientAsync(int compteGeneral, int compteClient, CancellationToken ct = default);

    // null si le prospect n'existe pas ou n'est pas dans le périmètre du représentant de l'utilisateur
    Task<FicheProspect?> LireProspectAsync(int numero, CancellationToken ct = default);

    // Contacts et historique des modifications d'un prospect (pas d'adresses, de jours de livraison ni de textes)
    Task<DetailClient?> LireDetailProspectAsync(int numero, CancellationToken ct = default);

    // Le tiers existe et entre dans le périmètre du représentant de l'utilisateur (pour les vues des modules)
    Task<bool> EstAccessibleAsync(CleTiers cle, CancellationToken ct = default);
}

// Client (compte général et auxiliaire) ou prospect (n°), comme les tables partagées PRT051F, PRT052F, PRT056F, PRT059F
public sealed record CleTiers(int CompteGeneral, int CompteClient, int Prospect)
{
    public static CleTiers Client(int compteGeneral, int compteClient) => new(compteGeneral, compteClient, 0);
    public static CleTiers DuProspect(int numero) => new(0, 0, numero);
    public bool EstProspect => Prospect != 0;
    public override string ToString() => EstProspect ? $"prospect {Prospect:00000}" : $"client {CompteGeneral} {CompteClient}";
}

public enum TypesTiers { Clients, Prospects, Tous }
public enum EtatTiers { Actifs, Clotures, Tous }

public sealed class CriteresTiers
{
    // Recherche libre : chaque mot dans le nom, le mot directeur, la ville, le téléphone ou le code postal
    public string Texte { get; set; } = "";
    public int? CompteGeneral { get; set; }
    public int? Representant { get; set; }
    public string CodeStat1 { get; set; } = "";
    public string CodeStat2 { get; set; } = "";
    public string CodeStat3 { get; set; } = "";
    public string Nature { get; set; } = "";
    public string Fabricant { get; set; } = "";
    public string Pays { get; set; } = "";
    public string Departement { get; set; } = "";
    public string CodePostal { get; set; } = "";       // commence par
    public string Siren { get; set; } = "";
    public string TypeCommande { get; set; } = "";     // CDTCDE : 1 ferme, 2 ouverte
    public string Qualite { get; set; } = "";          // CQUACL
    public TypesTiers Types { get; set; } = TypesTiers.Clients;
    public EtatTiers Etat { get; set; } = EtatTiers.Actifs;

    public CriteresTiers Copier() => (CriteresTiers)MemberwiseClone();
}

public sealed record TiersResume(
    bool Prospect, int CompteGeneral, int Numero, string Nom, string MotDirecteur, string CodePostal, string Ville, string Pays,
    string Telephone, int Representant, string NomRepresentant, bool Cloture, string Qualite);

// Fiche d'identité d'un client (FEN_SaisieClient, partie tiers) ; libellés des codes lus dans les tables (AA00081, B000F)
public sealed record FicheClient(
    int CompteGeneral, int CompteClient, string Nom, string MotDirecteur, string FormeJuridique,
    string Rue1, string Rue2, string CodePostal, string Ville, CodeTiers Pays, CodeTiers Departement,
    string Telephone, string Telecopie, string Email, string Siren, string Siret, string Ape,
    CodeTiers ModeReglement, int DelaiReglement, int JourReglement, int Arrete, string RegimeTva, string Monnaie,
    CodeTiers Representant, string Fabricant, CodeTiers Stat1, CodeTiers Stat2, CodeTiers Stat3, CodeTiers Nature,
    bool Revendeur, bool DonneurOrdre, bool Facture, string Qualite, string TypeCommande, string FacturationAuto,
    string FrequenceFacturation, int ExemplairesFacture, string Langue, decimal TauxCommission,
    DateOnly? Ouverture, DateOnly? Fermeture, DateOnly? PremiereCommande, DateOnly? DerniereCommande, string DernierDossier,
    string Commentaire, bool Cloture);

public sealed record CodeTiers(string Code, string Libelle)
{
    public static readonly CodeTiers Vide = new("", "");
    public override string ToString() => Code == "" ? "" : Libelle == "" ? Code : $"{Code} · {Libelle}";
}

// Libellés des codes (ConsultationClients R14)
public static class LibellesTiers
{
    public static string Qualite(string code) => code switch
    {
        "" => "",
        "1" => "Alerte à la commande",
        "2" => "Blocage commande, alerte devis",
        "3" => "Blocage commande et devis",
        "4" => "Blocage commande, devis et BL",
        "5" => "Blocage des livraisons",
        _ => code,
    };

    public static string TypeCommande(string code) => code switch { "1" => "Commande ferme", "2" => "Commande ouverte", _ => "" };

    // CMON (FEN_SaisieClient)
    public static string Monnaie(string code) => code switch { "E" => "Euro", "F" => "Franc", _ => code };

    // CDOP10, langue des documents (FEN_SaisieClient : 1 anglais, sinon français)
    public static string Langue(string code) => code == "1" ? "Anglais" : "Français";

    public static string Frequence(string code) => code switch { "Q" => "Quotidienne", "H" => "Hebdomadaire", "M" => "Mensuelle", _ => code };

    public static string FacturationAuto(string code) => code switch
    {
        "" or "N" => "Non",
        "1" => "Par dossier et par BL",
        "2" => "Par dossier et par adresse de livraison",
        "3" => "Par dossier",
        "4" => "Par BL",
        "5" => "Par adresse de livraison",
        "6" => "Une seule facture",
        "7" => "Par dossier, triée par article",
        _ => code,
    };
}

internal sealed class TiersService(TiersDb2 donnees, IUtilisateurCourant utilisateur, IDroits droits) : ITiers
{
    // Représentant imposé à l'utilisateur : portée du droit de consulter les tiers ; profil limité sans représentant : 0
    private async Task<int?> ImposeAsync(CancellationToken ct) =>
        RepresentantImpose.Depuis(await droits.PorteeAsync(DroitsNoyau.ConsulterTiers, ct));

    public async Task<ResultatRecherche<TiersResume>> RechercherAsync(CriteresTiers criteres, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var c = Normaliser(criteres);
        // Périmètre représentant : imposé quelle que soit la saisie ; profil limité sans représentant : aucun tiers
        if (await ImposeAsync(ct) is { } impose)
        {
            if (impose == 0) return new([], false);
            c.Representant = impose;
        }
        Controler(c);
        return await donnees.RechercherAsync(u.Societe, c, ct);
    }

    public async Task<FicheClient?> LireClientAsync(int compteGeneral, int compteClient, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var fiche = await donnees.LireClientAsync(u.Societe, compteGeneral, compteClient, ct);
        if (fiche is null) return null;
        var impose = await ImposeAsync(ct);
        return PerimetreRepresentant.Accessible(int.TryParse(fiche.Representant.Code, out var r) ? r : 0, impose) ? fiche : null;
    }

    public Task<int?> RepresentantImposeAsync(CancellationToken ct = default) => ImposeAsync(ct);

    public async Task<FicheProspect?> LireProspectAsync(int numero, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var fiche = await donnees.LireProspectAsync(u.Societe, numero, ct);
        if (fiche is null) return null;
        var impose = await ImposeAsync(ct);
        if (!PerimetreRepresentant.Accessible(int.TryParse(fiche.Representant.Code, out var r) ? r : 0, impose)) return null;
        // Client issu du prospect hors du périmètre : ni son nom ni le lien vers sa fiche
        if (impose is not null && fiche.Client is { } c && int.TryParse(c.Code.Split(' ')[^1], out var aux)
            && !await donnees.EstAccessibleAsync(u.Societe, impose, CleTiers.Client(int.Parse(c.Code.Split(' ')[0]), aux), ct))
            return fiche with { Client = c with { Libelle = "" }, ClientAccessible = false };
        return fiche;
    }

    public async Task<DetailClient?> LireDetailProspectAsync(int numero, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var impose = await ImposeAsync(ct);
        return await donnees.LireDetailAsync(u.Societe, CleTiers.DuProspect(numero), impose, ct);
    }

    public async Task<bool> EstAccessibleAsync(CleTiers cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await donnees.EstAccessibleAsync(u.Societe, await ImposeAsync(ct), cle, ct);
    }

    public async Task<DetailClient?> LireDetailClientAsync(int compteGeneral, int compteClient, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var impose = await ImposeAsync(ct);
        return await donnees.LireDetailAsync(u.Societe, CleTiers.Client(compteGeneral, compteClient), impose, ct);
    }

    internal static CriteresTiers Normaliser(CriteresTiers criteres)
    {
        var c = criteres.Copier();
        c.Texte = c.Texte.Trim();
        c.Nature = c.Nature.Trim().ToUpperInvariant();
        c.Fabricant = c.Fabricant.Trim().ToUpperInvariant();
        c.Pays = c.Pays.Trim().ToUpperInvariant();
        c.Departement = c.Departement.Trim().ToUpperInvariant();
        c.CodePostal = c.CodePostal.Trim();
        c.Siren = c.Siren.Trim();
        c.Qualite = c.Qualite.Trim();
        (c.CodeStat1, c.CodeStat2, c.CodeStat3) = (c.CodeStat1.Trim().ToUpperInvariant(), c.CodeStat2.Trim().ToUpperInvariant(),
            c.CodeStat3.Trim().ToUpperInvariant());
        return c;
    }

    // controlecriteres de FEN_Consultationclients : au moins un critère (le compte général, le type et l'état ne suffisent pas)
    internal static void Controler(CriteresTiers c)
    {
        var aucun = c.Texte == "" && c.Representant is null or 0 && c.CodeStat1 == "" && c.CodeStat2 == "" && c.CodeStat3 == ""
            && c.Nature == "" && c.Fabricant == "" && c.Pays == "" && c.Departement == "" && c.CodePostal == "" && c.Siren == ""
            && c.TypeCommande == "" && c.Qualite == "";
        if (aucun) throw new RegleMetierException("Vous devez renseigner au moins un critère.");
        if (c.Types == TypesTiers.Prospects && CritereClientSeul(c))
            throw new RegleMetierException("Le compte général et le type de commande ne s'appliquent qu'aux clients.");
    }

    // Critères sans équivalent pour un prospect (AX00F) ; les codes stat., la qualité et le SIREN s'appliquent aux deux
    internal static bool CritereClientSeul(CriteresTiers c) => c.CompteGeneral is > 0 || c.TypeCommande != "";
}

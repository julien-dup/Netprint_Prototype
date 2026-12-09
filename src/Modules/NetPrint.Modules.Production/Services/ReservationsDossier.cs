using NetPrint.Modules.Production.Contrats;
using NetPrint.Noyau.Droits;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Réservations de stock d'un dossier de fabrication (lot P6d) : reprise native du WinDev ReservationsStocks (fiche
// docs/production/fiches/ReservationStocks.md § 9), centrée sur le dossier (usage mesuré : 150 à 300 réservations par mois en
// sociétés 9, 11 et 22, presque toutes faites depuis les éléments ou les matières du dossier).
//   - Liste des réservations du dossier (AJ001 / AJ002), lignes avec réservé, sorti, reste et disponible (PRQENT − PRQRES).
//   - Création (§ 9.4) : papier (types de stock P, lignes AB003 à réserver F3WRES = O, papier codé, feuille / bobine du type de
//     stock, F3TSTO vide ou égal ; quantité proposée F3QTE × (100 + tolérance CCTOLP) / 100 si elle est dans l'unité de stock du
//     papier, sinon F3QTE signalée « non convertie ») ou matière (types M, lignes AB002 à réserver F2WRES = O, matière gérée
//     en stock GSTK = O ; quantité F2QTE) ; revue du 17/11 : le WinDev appliquait la tolérance à l'inverse (seulement quand la
//     conversion avait échoué), David préfère prévenir ; dépôt (dépôt principal par défaut), date d'utilisation (date de livraison du dossier
//     par défaut). Les lignes du dossier réservées passent à F3WRES / F2WRES = N avec F3RES / F2RES et la date d'utilisation.
//   - Modification (§ 9.7) : date d'utilisation, lignes (quantité au moins égale au sorti, dépôt, observation), ajout et
//     suppression de ligne (pas si déjà sortie), solde ou réactivation d'une ligne ; en-tête soldé si toutes les lignes le sont.
//   - Solde, réactivation (en-tête et lignes : le WinDev ne rouvrait que l'en-tête, B4), suppression (pas si soldée ou déjà
//     sortie) ; à la suppression, les lignes du dossier redeviennent à réserver (choix du 14/11, B8) ; au solde, le lien est gardé.
//   - Disponible insuffisant : avertissement seulement (David, 14/11), rendu après l'enregistrement.
//   - Enregistrement : une transaction (AJ001 / AJ002 journalisées le 14/11), n° « RV » (AA00082) pris sous verrou en sautant
//     les n° encore pris (le compteur de la société 9 a fait le tour), réservé des positions recalculé (Noyau.Stock.ReserveStock).
//   - Droits : reservations.creer / modifier / supprimer (ex-PRT000P1 du programme STO100, comme le WinDev), par IDroits.
//   - Non repris : réservation sur client sans dossier (1 cas depuis 2025), lots (RDLOT jamais renseigné), bon de réservation
//     (édition PDF plus tard), copie, liste générale hors dossier.
//   - À reprendre : une requête par réservation pour les lignes (une seule par dossier suffirait), désignation du papier écrite
//     trois fois en SQL, droits des réservations demandés un par un à l'ouverture (IDroits.DroitsAsync les lirait en une fois).
// =====================================================================
public interface IReservationsDossier
{
    Task<ReservationsDossierLues?> LireAsync(int numero, string cle, CancellationToken ct = default);

    // Nouvelle réservation préparée depuis les lignes à réserver du dossier pour un type de stock
    Task<ReservationSaisie> PreparerAsync(int numero, string cle, string typeStock, CancellationToken ct = default);

    // Création (Numero = 0) ou modification ; avertissements de disponible rendus après l'enregistrement
    // SaisieReservationInvalideException : erreurs ; RegleMetierException : droits, dossier soldé, modification concurrente
    Task<ResultatReservation> EnregistrerAsync(int numero, string cle, ReservationSaisie saisie, CancellationToken ct = default);

    Task SolderAsync(int numero, string cle, int reservation, string empreinte, CancellationToken ct = default);
    Task ReactiverAsync(int numero, string cle, int reservation, string empreinte, CancellationToken ct = default);
    Task SupprimerAsync(int numero, string cle, int reservation, string empreinte, CancellationToken ct = default);
}

public sealed record TypeStockReservation(string Code, string Libelle, string Nature);   // nature P papier, M matière

public sealed record ReservationsDossierLues(
    int Numero, string Cle, string Designation, bool Solde, bool PeutCreer, bool PeutModifier, bool PeutSupprimer,
    IReadOnlyList<TypeStockReservation> TypesStock, int DepotPrincipal, DateOnly? DateLivraison, IReadOnlyList<Reservation> Reservations);

public sealed record Reservation(int Numero, string TypeStock, string Nature, int Depot, DateOnly? DateReservation, DateOnly? DateUtilisation,
    bool Soldee, IReadOnlyList<LigneReservation> Lignes, string Empreinte)
{
    public bool Entamee => Lignes.Any(l => l.Sortie > 0);
}

public sealed class LigneReservation
{
    public int Ligne { get; set; }                    // 0 : nouvelle ligne
    public string Reference { get; set; } = "";       // papier (B7000F) ou matière (C000F), 6 chiffres
    public decimal? Quantite { get; set; }            // réservée, en unité de stock
    public int? Depot { get; set; }                   // vide : dépôt de la réservation
    public string Observation { get; set; } = "";
    public bool Soldee { get; set; }
    public int LigneDossier { get; set; }             // F3LIG / F2LIG d'origine (0 : sans ligne)

    // Lus
    public string Designation { get; set; } = "";
    public string Unite { get; set; } = "";
    public decimal Sortie { get; set; }
    public decimal? Disponible { get; set; }          // PRQENT − PRQRES de la position (dépôt de la ligne ou de la réservation)
    public string Alerte { get; set; } = "";          // au chargement depuis le dossier : référence d'un autre type de stock

    public decimal Reste => Math.Max(0, (Quantite ?? 0) - Sortie);

    public LigneReservation Copier() => (LigneReservation)MemberwiseClone();
}

public sealed class ReservationSaisie
{
    public int Numero { get; set; }                   // 0 : nouvelle réservation
    public string TypeStock { get; set; } = "";
    public string Nature { get; set; } = "";          // P / M (lu)
    public int Depot { get; set; }
    public DateOnly? DateUtilisation { get; set; }
    public List<LigneReservation> Lignes { get; set; } = [];
    public string Empreinte { get; set; } = "";       // en modification

    public ReservationSaisie Copier()
    {
        var c = (ReservationSaisie)MemberwiseClone();
        c.Lignes = [.. Lignes.Select(l => l.Copier())];
        return c;
    }
}

public sealed record ResultatReservation(int Numero, IReadOnlyList<string> Avertissements);

public sealed record ErreurReservation(int Index, string Zone, string Message);   // Index -1 : en-tête

public sealed class SaisieReservationInvalideException(IReadOnlyList<ErreurReservation> erreurs) : Exception(string.Join(" ", erreurs.Select(e => e.Message)))
{
    public IReadOnlyList<ErreurReservation> Erreurs { get; } = erreurs;
}

// Référence d'une ligne connue et compatible avec le type de stock (lue en base)
internal sealed record ReferenceReservation(bool Existe, bool TypeCompatible, string Designation, string Unite);

internal sealed class ReservationsDossierService(ReservationsDossierDb2 donnees, IDroits droits, ITiers tiers, IUtilisateurCourant utilisateur)
    : IReservationsDossier
{

    public async Task<ReservationsDossierLues?> LireAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lu = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), await tiers.RepresentantImposeAsync(ct), ct);
        if (lu is null) return null;
        return lu with
        {
            PeutCreer = !lu.Solde && await droits.PeutAsync(DroitsProductionCatalogue.CreerReservation, ct),
            PeutModifier = !lu.Solde && await droits.PeutAsync(DroitsProductionCatalogue.ModifierReservation, ct),
            PeutSupprimer = !lu.Solde && await droits.PeutAsync(DroitsProductionCatalogue.SupprimerReservation, ct),
        };
    }

    public async Task<ReservationSaisie> PreparerAsync(int numero, string cle, string typeStock, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await ExigerDroitAsync(1, ct);
        var representant = await tiers.RepresentantImposeAsync(ct);
        if (await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), representant, ct) is not { Solde: false })
            throw new RegleMetierException("Le dossier est soldé ou inaccessible : il ne se réserve plus.");
        return await donnees.PreparerAsync(u.Societe, numero, UrlsProduction.CleLue(cle), typeStock, representant, ct)
               ?? throw new RegleMetierException("Type de stock inconnu (papier ou matière) ou dossier inaccessible.");
    }

    public async Task<ResultatReservation> EnregistrerAsync(int numero, string cle, ReservationSaisie saisie, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await ExigerDroitAsync(saisie.Numero == 0 ? 1 : 2, ct);
        var s = Normaliser(saisie);
        var erreurs = Controler(s, await donnees.VerifierAsync(u.Societe, s, ct), DateOnly.FromDateTime(DateTime.Today));
        if (erreurs.Count > 0) throw new SaisieReservationInvalideException(erreurs);
        return await donnees.EnregistrerAsync(u.Societe, u.Profil, numero, UrlsProduction.CleLue(cle), s, Empreinte,
            await tiers.RepresentantImposeAsync(ct), ct);
    }

    public Task SolderAsync(int numero, string cle, int reservation, string empreinte, CancellationToken ct = default) =>
        ActionAsync(2, (s, r) => donnees.SolderAsync(s, numero, UrlsProduction.CleLue(cle), reservation, empreinte, Empreinte, r, true, ct), ct);

    public Task ReactiverAsync(int numero, string cle, int reservation, string empreinte, CancellationToken ct = default) =>
        ActionAsync(2, (s, r) => donnees.SolderAsync(s, numero, UrlsProduction.CleLue(cle), reservation, empreinte, Empreinte, r, false, ct), ct);

    public Task SupprimerAsync(int numero, string cle, int reservation, string empreinte, CancellationToken ct = default) =>
        ActionAsync(3, (s, r) => donnees.SupprimerAsync(s, numero, UrlsProduction.CleLue(cle), reservation, empreinte, Empreinte, r, ct), ct);

    private async Task ActionAsync(int option, Func<int, int?, Task> action, CancellationToken ct)
    {
        var u = await utilisateur.ExigerAsync();
        await ExigerDroitAsync(option, ct);
        await action(u.Societe, await tiers.RepresentantImposeAsync(ct));
    }

    private async Task ExigerDroitAsync(int option, CancellationToken ct)
    {
        var droit = option switch
        {
            1 => DroitsProductionCatalogue.CreerReservation,
            2 => DroitsProductionCatalogue.ModifierReservation,
            _ => DroitsProductionCatalogue.SupprimerReservation,
        };
        if (!await droits.PeutAsync(droit, ct))
            throw new AccesRefuseException(option switch
            {
                1 => "Vous n'êtes pas autorisé à la création de réservation.",
                2 => "Vous n'êtes pas autorisé à la modification de réservation.",
                _ => "Vous n'êtes pas autorisé à la suppression de réservation.",
            });
    }

    // Empreinte d'une réservation lue (modification concurrente)
    internal static string Empreinte(Reservation r) => string.Join("§", r.Soldee, r.DateUtilisation, r.Depot,
        string.Join("§", r.Lignes.OrderBy(l => l.Ligne).Select(l => $"{l.Ligne}|{l.Reference}|{l.Quantite}|{l.Sortie}|{l.Depot}|{l.Soldee}|{l.Observation.Length}:{l.Observation}")));

    internal static ReservationSaisie Normaliser(ReservationSaisie saisie)
    {
        var s = saisie.Copier();
        s.TypeStock = (s.TypeStock ?? "").Trim().ToUpperInvariant();
        foreach (var l in s.Lignes)
        {
            l.Reference = (l.Reference ?? "").Trim() is var r && r.All(char.IsDigit) && r.Length is > 0 and <= 6 ? r.PadLeft(6, '0') : (l.Reference ?? "").Trim();
            l.Observation = (l.Observation ?? "").Trim() is var o && o.Length > 120 ? o[..120] : (l.Observation ?? "").Trim();
            if (l.Quantite is { } q) l.Quantite = Math.Round(q, 3, MidpointRounding.AwayFromZero);
            if (l.Depot == 0) l.Depot = null;
        }
        return s;
    }

    // Contrôles de FEN_SaisieResa.Controle (§ 9.6) ; refs : une par ligne
    internal static List<ErreurReservation> Controler(ReservationSaisie s, IReadOnlyList<ReferenceReservation> refs, DateOnly aujourdhui)
    {
        var e = new List<ErreurReservation>();
        if (s.DateUtilisation is null) e.Add(new(-1, nameof(s.DateUtilisation), "La date d'utilisation est obligatoire."));
        else if (s.Numero == 0 && s.DateUtilisation < aujourdhui)
            e.Add(new(-1, nameof(s.DateUtilisation), "La date d'utilisation ne peut pas précéder la date de réservation."));
        if (s.Depot <= 0) e.Add(new(-1, nameof(s.Depot), "Le dépôt est obligatoire."));
        if (s.Lignes.Count == 0) e.Add(new(-1, "", "Une réservation a au moins une ligne."));
        for (var i = 0; i < s.Lignes.Count; i++)
        {
            var l = s.Lignes[i];
            if (l.Soldee && l.Ligne > 0) continue;   // ligne enregistrée soldée : gardée telle quelle
            var r = refs[i];
            if (l.Reference == "") e.Add(new(i, nameof(l.Reference), "La référence est obligatoire."));
            else if (!r.Existe) e.Add(new(i, nameof(l.Reference), s.Nature == "M" ? "La référence matière n'existe pas." : "La référence papier n'existe pas."));
            else if (!r.TypeCompatible)
                e.Add(new(i, nameof(l.Reference), s.Nature == "M"
                    ? "La matière doit être du type de stock de la réservation."
                    : "Le papier doit être du type de stock de la réservation (et du même type feuille ou bobine)."));
            if (l.Quantite is not > 0 || l.Quantite >= 100_000_000) e.Add(new(i, nameof(l.Quantite), "La quantité doit être renseignée."));
            else if (l.Quantite < l.Sortie) e.Add(new(i, nameof(l.Quantite), "La quantité ne doit pas être inférieure à la quantité utilisée."));
            if (l.Depot is < 0 or > 999) e.Add(new(i, nameof(l.Depot), "Dépôt de 1 à 999."));
        }
        if (s.Lignes.Count > 999) e.Add(new(-1, "", "Une réservation a au plus 999 lignes."));
        return e;
    }
}

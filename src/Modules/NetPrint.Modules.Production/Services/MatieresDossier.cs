using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Matières d'un dossier (DOS530, lot P4c ; AB002) : une ligne est une matière (code C000F, ou 999999 « non codée » avec un
// libellé), avec un fournisseur facultatif (B500F) et une quantité en unité de stock, ou une ligne de texte (F2LTXT = O).
//   - Contrôles (SPCTL) : matière > 0, connue de C000F si codée, libellé si non codée ; fournisseur connu ; quantité > 0 ;
//     texte obligatoire sur une ligne de texte.
//   - Enregistrement (SPSOR) : une transaction ; matière codée « à réserver » (F2WRES = O), non codée non (N), ligne de texte à
//     blanc, sauf ligne déjà réservée (F2RES) dont l'indicateur est gardé ; historique DOS040 « MA ».
//   - ÉCARTS : n° de ligne stables (DOS530 effaçait et renumérotait tout) : une nouvelle ligne prend le n° suivant le plus grand,
//     en fin de liste ; ligne réservée (F2RES) : ni supprimée ni changée de matière ou de quantité (la réservation viserait une
//     autre matière) ; type de stock et dépôt d'une ligne existante gardés (DOS530 remettait le type de stock à blanc) ; seules
//     les zones du type de ligne sont réécrites (commentaire d'une matière, libellé d'une matière codée gardés) ; lignes
//     inchangées non recontrôlées.
//   - Mesuré depuis 2025 : 203 modifications sur 172 dossiers ; 33 198 lignes en société 22, 4 812 en 9, 1 678 en 11 (577
//     réservées) ; lignes de texte : 6.
// =====================================================================
public interface IMatieresDossier
{
    Task<MatieresDossierLues?> LireAsync(int numero, string cle, CancellationToken ct = default);

    // SaisieMatieresInvalideException : erreurs par ligne ; RegleMetierException : droits, soldé, modification concurrente, réservation
    Task EnregistrerAsync(int numero, string cle, IReadOnlyList<LigneMatiereDossier> lignes, string empreinte, CancellationToken ct = default);
}

public sealed record MatieresDossierLues(int Numero, string Cle, TypeDossier Type, string Designation, bool Solde, bool Modifiable,
    IReadOnlyList<LigneMatiereDossier> Lignes, string Empreinte);

// Ligne = 0 pour une nouvelle ligne ; Libelle : celui de la matière (C000F) ou saisi si non codée ; Unite, NomFournisseur, Reservee : lus
public sealed class LigneMatiereDossier
{
    public int Ligne { get; set; }
    public bool Texte { get; set; }
    public int? Matiere { get; set; }                 // 999999 : non codée
    public string Libelle { get; set; } = "";
    public int? Fournisseur { get; set; }
    public decimal? Quantite { get; set; }
    public string Commentaire { get; set; } = "";     // F2TXT (ligne de texte)
    public string Unite { get; set; } = "";
    public string NomFournisseur { get; set; } = "";
    public bool Reservee { get; set; }                // F2RES ≠ 0

    public LigneMatiereDossier Copier() => (LigneMatiereDossier)MemberwiseClone();
}

public sealed record ErreurMatiere(int Index, string Zone, string Message);

public sealed class SaisieMatieresInvalideException(IReadOnlyList<ErreurMatiere> erreurs) : Exception(string.Join(" ", erreurs.Select(e => e.Message)))
{
    public IReadOnlyList<ErreurMatiere> Erreurs { get; } = erreurs;
}

// Existence des références d'une ligne (une lecture par code)
internal sealed record ReferencesMatiere(bool MatiereExiste, bool FournisseurExiste);

internal sealed class MatieresDossierService(MatieresDossierDb2 donnees, SaisieEnteteDossierDb2 droits, ITiers tiers, IUtilisateurCourant utilisateur)
    : IMatieresDossier
{
    public const int NonCodee = 999999;
    public const int MaximumLignes = 999;   // F2LIG (3,0)

    public async Task<MatieresDossierLues?> LireAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lu = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), await tiers.RepresentantImposeAsync(ct), ct);
        if (lu is null) return null;
        var modifiable = !lu.Solde && await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct);
        return lu with { Modifiable = modifiable, Empreinte = Empreinte(lu.Lignes) };
    }

    public async Task EnregistrerAsync(int numero, string cle, IReadOnlyList<LigneMatiereDossier> lignes, string empreinte, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.");
        var saisies = lignes.Select(Normaliser).ToList();
        // Lignes inchangées non recontrôlées : une ancienne ligne incohérente (matière supprimée, quantité 0) ne bloque pas le dossier
        var lu = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), await tiers.RepresentantImposeAsync(ct), ct)
                 ?? throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus ou ne vous est pas accessible.");
        var inchangees = lu.Lignes.Where(l => l.Ligne > 0).ToDictionary(l => l.Ligne, l => Empreinte([Normaliser(l)]));
        var erreurs = Controler(saisies, await donnees.VerifierAsync(u.Societe, saisies, ct))
            .Where(e => !(e.Zone != "" && saisies[e.Index].Ligne > 0 && inchangees.TryGetValue(saisies[e.Index].Ligne, out var x)
                          && x == Empreinte([saisies[e.Index]]))).ToList();
        if (erreurs.Count > 0) throw new SaisieMatieresInvalideException(erreurs);
        await donnees.EnregistrerAsync(u.Societe, u.Profil, numero, UrlsProduction.CleLue(cle), saisies, empreinte, Empreinte,
            await tiers.RepresentantImposeAsync(ct), ct);
    }

    internal static string Empreinte(IEnumerable<LigneMatiereDossier> lignes) => string.Join("§", lignes.OrderBy(l => l.Ligne).Select(l =>
        string.Join("|", l.Ligne, l.Texte, l.Matiere, l.Matiere == NonCodee ? l.Libelle : "", l.Fournisseur, l.Quantite, l.Commentaire, l.Reservee)));

    // F2WRES : matière codée à réserver, non codée non, ligne de texte à blanc
    internal static string AReserver(LigneMatiereDossier l) => l.Texte ? " " : l.Matiere == NonCodee ? "N" : "O";

    internal static LigneMatiereDossier Normaliser(LigneMatiereDossier saisie)
    {
        var l = saisie.Copier();
        static string Coupe(string? v, int n)
        {
            var t = (v ?? "").Trim();
            return t.Length > n ? t[..n] : t;
        }
        if (l.Texte)
        {
            (l.Matiere, l.Libelle, l.Fournisseur, l.Quantite) = (null, "", null, null);
            l.Commentaire = Coupe(l.Commentaire, 60);
        }
        else
        {
            l.Commentaire = "";
            l.Libelle = l.Matiere == NonCodee ? Coupe(l.Libelle, 30) : "";
            if (l.Fournisseur == 0) l.Fournisseur = null;
            if (l.Quantite is { } q) l.Quantite = Math.Round(q, 3, MidpointRounding.AwayFromZero);   // F2QTE (10,3)
        }
        return l;
    }

    internal static List<ErreurMatiere> Controler(IReadOnlyList<LigneMatiereDossier> lignes, IReadOnlyList<ReferencesMatiere> refs)
    {
        var erreurs = new List<ErreurMatiere>();
        if (lignes.Count > MaximumLignes) erreurs.Add(new(0, "", $"Un dossier a au plus {MaximumLignes} lignes de matières."));
        for (var i = 0; i < lignes.Count; i++)
        {
            var l = lignes[i];
            void Erreur(string zone, string message) => erreurs.Add(new(i, zone, message));
            if (l.Texte)
            {
                if (l.Commentaire == "") Erreur(nameof(l.Commentaire), "Saisissez le texte de la ligne.");
                continue;
            }
            if (l.Matiere is not > 0 || l.Matiere > NonCodee) Erreur(nameof(l.Matiere), "Indiquez la matière (999999 : non codée).");
            else if (l.Matiere != NonCodee && !refs[i].MatiereExiste) Erreur(nameof(l.Matiere), "Matière inconnue.");
            else if (l.Matiere == NonCodee && l.Libelle == "") Erreur(nameof(l.Libelle), "Indiquez le libellé de la matière non codée.");
            if (l.Fournisseur is < 0 or > 999) Erreur(nameof(l.Fournisseur), "Fournisseur de 1 à 999.");
            else if (l.Fournisseur is > 0 && !refs[i].FournisseurExiste) Erreur(nameof(l.Fournisseur), "Fournisseur inconnu.");
            if (l.Quantite is not > 0 || l.Quantite >= 10_000_000) Erreur(nameof(l.Quantite), "Quantité positive obligatoire (moins de 10 000 000).");
        }
        return erreurs;
    }
}

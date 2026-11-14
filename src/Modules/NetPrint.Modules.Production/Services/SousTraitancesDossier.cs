using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Sous-traitances d'un dossier (DOS540, lot P7d ; AB006), jumelle des matières (DOS530) : une ligne est une sous-traitance
// (fournisseur B500F et opération D000F, chacun codé ou 999 « non codé » avec un libellé, quantité entière) ou une ligne de texte
// (F6LTXT = O, 60 caractères).
//   - Contrôles (SPCTL) : fournisseur > 0, connu si codé, libellé si non codé ; idem pour l'opération ; fournisseur et opération
//     codés : le lien fournisseur-opération (AZ00F) existe ; quantité > 0 ; texte obligatoire sur une ligne de texte.
//   - Libellés stockés pour toutes les lignes (R5) : fournisseur B500F.PRS, opération AZ00F.HLIB (lien) ou D000F.OLIB.
//   - Enregistrement (SPSOR) : une transaction, historique DOS040 « ST ».
//   - ÉCARTS : n° de ligne stables (DOS540 effaçait et renumérotait tout), dossier soldé en lecture seule (contrôle en
//     commentaire dans DOS540), lignes inchangées non recontrôlées ni réécrites (libellés figés gardés).
// =====================================================================
public interface ISousTraitancesDossier
{
    Task<SousTraitancesLues?> LireAsync(int numero, string cle, CancellationToken ct = default);

    Task EnregistrerAsync(int numero, string cle, IReadOnlyList<LigneSousTraitanceDossier> lignes, string empreinte, CancellationToken ct = default);
}

public sealed record SousTraitancesLues(int Numero, string Cle, string Designation, bool Solde, bool Modifiable,
    IReadOnlyList<LigneSousTraitanceDossier> Lignes, string Empreinte);

public sealed class LigneSousTraitanceDossier
{
    public int Ligne { get; set; }                     // F6LIG ; 0 : nouvelle
    public bool Texte { get; set; }                    // F6LTXT = O
    public int? Fournisseur { get; set; }              // 999 : non codé
    public string LibelleFournisseur { get; set; } = "";
    public int? Operation { get; set; }                // 999 : non codée
    public string LibelleOperation { get; set; } = "";
    public long? Quantite { get; set; }                // F6QTE (8, 0)
    public string Commentaire { get; set; } = "";      // F6TXT

    public LigneSousTraitanceDossier Copier() => (LigneSousTraitanceDossier)MemberwiseClone();
}

public sealed record ErreurSousTraitance(int Index, string Zone, string Message);

public sealed class SaisieSousTraitancesInvalideException(IReadOnlyList<ErreurSousTraitance> erreurs) : Exception(string.Join(" ", erreurs.Select(e => e.Message)))
{
    public IReadOnlyList<ErreurSousTraitance> Erreurs { get; } = erreurs;
}

// Libellés trouvés dans les référentiels (null : inconnu) ; LienExiste : AZ00F pour un fournisseur et une opération codés
internal sealed record ReferencesSousTraitance(string? Fournisseur, string? Operation, bool LienExiste);

internal sealed class SousTraitancesDossierService(SousTraitancesDossierDb2 donnees, SaisieEnteteDossierDb2 droits, ITiers tiers,
    IUtilisateurCourant utilisateur) : ISousTraitancesDossier
{
    public const int NonCode = 999;
    public const int MaximumLignes = 999;            // F6LIG (3, 0)

    public async Task<SousTraitancesLues?> LireAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lu = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), await tiers.RepresentantImposeAsync(ct), ct);
        if (lu is null) return null;
        var modifiable = !lu.Solde && await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct);
        return lu with { Modifiable = modifiable, Empreinte = Empreinte(lu.Lignes) };
    }

    public async Task EnregistrerAsync(int numero, string cle, IReadOnlyList<LigneSousTraitanceDossier> lignes, string empreinte, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.");
        var c = UrlsProduction.CleLue(cle);
        var representant = await tiers.RepresentantImposeAsync(ct);
        var lu = await donnees.LireAsync(u.Societe, numero, c, representant, ct)
                 ?? throw new RegleMetierException($"Le dossier {numero:00000}/{c} n'existe plus ou ne vous est pas accessible.");
        if (lu.Solde) throw new RegleMetierException("Le dossier est soldé : ses sous-traitances ne peuvent plus être modifiées.");
        var saisies = lignes.Select(Normaliser).ToList();
        var refs = await donnees.VerifierAsync(u.Societe, saisies, ct);
        // Lignes inchangées non recontrôlées (un fournisseur ou un lien supprimé depuis ne bloque pas le dossier)
        var inchangees = lu.Lignes.ToDictionary(l => l.Ligne, l => Empreinte([Normaliser(l)]));
        var erreurs = Controler(saisies, refs).Where(e => e.Index < 0 || !(saisies[e.Index].Ligne > 0
            && inchangees.TryGetValue(saisies[e.Index].Ligne, out var x) && x == Empreinte([saisies[e.Index]]))).ToList();
        if (erreurs.Count > 0) throw new SaisieSousTraitancesInvalideException(erreurs);
        // Libellés des parties codées recopiés des référentiels (R5)
        for (var i = 0; i < saisies.Count; i++)
        {
            var l = saisies[i];
            if (l.Texte) continue;
            if (l.Fournisseur != NonCode && refs[i].Fournisseur is { } f) l.LibelleFournisseur = f;
            if (l.Operation != NonCode && refs[i].Operation is { } o) l.LibelleOperation = o;
        }
        await donnees.EnregistrerAsync(u.Societe, u.Profil, numero, c, saisies, empreinte, Empreinte, representant, ct);
    }

    internal static string Empreinte(IEnumerable<LigneSousTraitanceDossier> lignes) => string.Join("§", lignes.OrderBy(l => l.Ligne).Select(l =>
        string.Join("|", l.Ligne, l.Texte, l.Fournisseur, l.Fournisseur == NonCode ? l.LibelleFournisseur : "", l.Operation,
            l.Operation == NonCode ? l.LibelleOperation : "", l.Quantite, l.Commentaire)));

    internal static LigneSousTraitanceDossier Normaliser(LigneSousTraitanceDossier saisie)
    {
        var l = saisie.Copier();
        static string Coupe(string? v, int n)
        {
            var t = (v ?? "").Trim();
            return t.Length > n ? t[..n] : t;
        }
        if (l.Texte)
        {
            (l.Fournisseur, l.LibelleFournisseur, l.Operation, l.LibelleOperation, l.Quantite) = (null, "", null, "", null);
            l.Commentaire = Coupe(l.Commentaire, 60);
        }
        else
        {
            l.Commentaire = "";
            (l.LibelleFournisseur, l.LibelleOperation) = (Coupe(l.LibelleFournisseur, 25), Coupe(l.LibelleOperation, 25));
        }
        return l;
    }

    internal static List<ErreurSousTraitance> Controler(IReadOnlyList<LigneSousTraitanceDossier> lignes, IReadOnlyList<ReferencesSousTraitance> refs)
    {
        var erreurs = new List<ErreurSousTraitance>();
        if (lignes.Count > MaximumLignes) erreurs.Add(new(-1, "", $"Un dossier a au plus {MaximumLignes} lignes de sous-traitance."));
        for (var i = 0; i < lignes.Count; i++)
        {
            var l = lignes[i];
            void Erreur(string zone, string message) => erreurs.Add(new(i, zone, message));
            if (l.Texte)
            {
                if (l.Commentaire == "") Erreur(nameof(l.Commentaire), "Saisissez le texte de la ligne.");
                continue;
            }
            if (l.Fournisseur is not (> 0 and <= NonCode)) Erreur(nameof(l.Fournisseur), "Indiquez le fournisseur (999 : non codé).");
            else if (l.Fournisseur == NonCode && l.LibelleFournisseur == "") Erreur(nameof(l.LibelleFournisseur), "Indiquez le nom du fournisseur non codé.");
            else if (l.Fournisseur != NonCode && refs[i].Fournisseur is null) Erreur(nameof(l.Fournisseur), "Fournisseur inconnu.");
            if (l.Operation is not (> 0 and <= NonCode)) Erreur(nameof(l.Operation), "Indiquez l'opération (999 : non codée).");
            else if (l.Operation == NonCode && l.LibelleOperation == "") Erreur(nameof(l.LibelleOperation), "Indiquez le libellé de l'opération non codée.");
            else if (l.Operation != NonCode && refs[i].Operation is null) Erreur(nameof(l.Operation), "Opération inconnue.");
            else if (l.Fournisseur is > 0 and < NonCode && l.Operation is > 0 and < NonCode && refs[i].Fournisseur is not null && !refs[i].LienExiste)
                Erreur(nameof(l.Operation), "Ce fournisseur ne fait pas cette opération (lien fournisseur-opération).");
            if (l.Quantite is not > 0 || l.Quantite > 99_999_999) Erreur(nameof(l.Quantite), "Quantité entière positive obligatoire.");
        }
        return erreurs;
    }
}

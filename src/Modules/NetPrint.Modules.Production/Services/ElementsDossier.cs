using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Éléments d'un dossier de fabrication (DOS520, lot P3a) : papier, sorte, grammage, coloris, formats, machine, poses,
// couleurs, gâches de chaque élément ; ajout, modification, suppression ; recalcul des tours, mètres et quantité de papier en
// unité de stock (CALNTR, RecalculElements : tours arrondis à la feuille supérieure, comme DOS520).
//   - Contrôles (tronc commun de SPCTR4) : élément renseigné (sorte ou machine), sorte (AA00081 « SP »), sous-sorte de la sorte
//     (AE0004), papier codé (B7000F), coloris du papier (AA00081 « KL »), machine (C800F).
//   - Enregistrement (SPVAL) : feuille ou bobine d'après la hauteur du papier, unité de stock du papier (sinon feuilles UN ou
//     mètres ML), papier à commander / réserver si la provenance est S ou N (et pas déjà commandé / réservé).
//   - Dossier soldé : en lecture seule (DOS0048). Droits : modification de DOS500C (AOPT03), DOS520 n'en a pas en propre.
//   - ÉCART : les n° d'élément gardés ne changent plus (DOS520 supprimait tout et renumérotait, ce qui cassait les liens des
//     autres programmes vers un n° d'élément) ; un nouvel élément prend le n° suivant le plus grand restant ; imposition (P3b), coloris d'impression,
//     informations complémentaires, outils (P3c) et stock (P6) viendront ensuite.
// =====================================================================
public interface IElementsDossier
{
    Task<ElementsDossierLus?> LireAsync(int numero, string cle, CancellationToken ct = default);

    // SaisieElementsInvalideException : erreurs par élément ; RegleMetierException : droits, dossier soldé, modification concurrente
    Task EnregistrerAsync(int numero, string cle, IReadOnlyList<ElementSaisi> elements, string empreinte, CancellationToken ct = default);
}

public sealed record ElementsDossierLus(
    int Numero, string Cle, TypeDossier Type, string Designation, long Quantite, string MachinePrincipale, bool Solde, bool Modifiable,
    IReadOnlyList<ElementSaisi> Elements, string Empreinte);

// Élément saisi ; Ligne = 0 pour un nouvel élément. Zones calculées (tours, mètres, quantité) en lecture seule.
public sealed class ElementSaisi
{
    public int Ligne { get; set; }
    public string Designation { get; set; } = "";
    public string Sorte { get; set; } = "";
    public string SousSorte { get; set; } = "";
    public int? Papier { get; set; }                 // 999999 : papier non codé
    public int? Grammage { get; set; }
    public string Coloris { get; set; } = "";
    public string Provenance { get; set; } = "";
    public int? Fournisseur { get; set; }
    public decimal? LargeurFini { get; set; }
    public decimal? HauteurFini { get; set; }
    public decimal? LargeurOuvert { get; set; }
    public decimal? HauteurOuvert { get; set; }
    public int? LargeurTirage { get; set; }
    public int? HauteurTirage { get; set; }
    public int? LargeurPapier { get; set; }
    public int? HauteurPapier { get; set; }
    public string Machine { get; set; } = "";
    public int? Poses { get; set; }
    public int? Idem { get; set; }
    public int? Pages { get; set; }
    public string Pli { get; set; } = "";
    public int? CouleursRecto { get; set; }
    public int? CouleursVerso { get; set; }
    public int? GacheVariable { get; set; }          // % (sinon celle du dossier)
    public int? GacheFixe { get; set; }              // tours
    public int? NbFeuilles { get; set; }             // feuilles au format de tirage dans le papier
    public long? QuantiteElement { get; set; }       // sinon celle du dossier
    public int? Plaques { get; set; }                // AB003B

    // Calculé à l'enregistrement
    public decimal Tours { get; set; }
    public decimal Metres { get; set; }
    public decimal QuantitePapier { get; set; }
    public string Unite { get; set; } = "";
    public string FeuilleOuBobine { get; set; } = "";

    public ElementSaisi Copier() => (ElementSaisi)MemberwiseClone();

    public string Libelle => Ligne > 0 ? $"Élément {Ligne}" : "Nouvel élément";
}

public sealed record ErreurElement(int Index, string Zone, string Message);

public sealed class SaisieElementsInvalideException(IReadOnlyList<ErreurElement> erreurs)
    : Exception(string.Join(" ", erreurs.Select(e => e.Message)))
{
    public IReadOnlyList<ErreurElement> Erreurs { get; } = erreurs;
}

// Existence des références d'un élément (une lecture par code renseigné)
internal sealed record ReferencesElement(bool SorteExiste, bool SousSorteExiste, bool PapierExiste, bool ColorisExiste, bool MachineExiste);

internal sealed class ElementsDossierService(ElementsDossierDb2 donnees, SaisieEnteteDossierDb2 droits, ITiers tiers, IUtilisateurCourant utilisateur)
    : IElementsDossier
{
    public const int MaximumElements = 30;   // IDESCR OCCURS(30)
    public const int PapierNonCode = 999999;

    public async Task<ElementsDossierLus?> LireAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lus = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), await tiers.RepresentantImposeAsync(ct), ct);
        if (lus is null) return null;
        var modifiable = !lus.Solde && await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct);
        return lus with { Modifiable = modifiable, Empreinte = Empreinte(lus.Elements) };
    }

    public async Task EnregistrerAsync(int numero, string cle, IReadOnlyList<ElementSaisi> elements, string empreinte, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.");
        if (elements.Count > MaximumElements) throw new RegleMetierException($"Un dossier a au plus {MaximumElements} éléments.");
        var saisis = elements.Select(Normaliser).ToList();
        var refs = await donnees.VerifierAsync(u.Societe, saisis, ct);
        var erreurs = Controler(saisis, refs);
        if (erreurs.Count > 0) throw new SaisieElementsInvalideException(erreurs);
        await donnees.EnregistrerAsync(u.Societe, u.Profil, numero, UrlsProduction.CleLue(cle), saisis, empreinte, Empreinte,
            await tiers.RepresentantImposeAsync(ct), ct);
    }

    // Empreinte des éléments lus (modification concurrente)
    internal static string Empreinte(IEnumerable<ElementSaisi> elements) => string.Join("§", elements.OrderBy(e => e.Ligne).Select(e => string.Join("|",
        e.Ligne, e.Designation, e.Sorte, e.SousSorte, e.Papier, e.Grammage, e.Coloris, e.Provenance, e.Fournisseur, e.LargeurFini, e.HauteurFini,
        e.LargeurOuvert, e.HauteurOuvert, e.LargeurTirage, e.HauteurTirage, e.LargeurPapier, e.HauteurPapier, e.Machine, e.Poses, e.Idem, e.Pages,
        e.Pli, e.CouleursRecto, e.CouleursVerso, e.GacheVariable, e.GacheFixe, e.NbFeuilles, e.QuantiteElement, e.Plaques)));

    // Codes en majuscules, textes coupés à la longueur des zones AB003 ; idem et pages au moins 1 (valeurs par défaut de DOS520)
    internal static ElementSaisi Normaliser(ElementSaisi saisi)
    {
        var e = saisi.Copier();
        static string Code(string? v, int n) => Coupe((v ?? "").Trim().ToUpperInvariant(), n);
        static string Coupe(string v, int n) => v.Length > n ? v[..n] : v;
        e.Designation = Coupe((e.Designation ?? "").Trim(), 25);
        e.Sorte = Code(e.Sorte, 6);
        e.SousSorte = Code(e.SousSorte, 3);
        e.Coloris = Code(e.Coloris, 3);
        e.Provenance = Code(e.Provenance, 1);
        e.Machine = Code(e.Machine, 3);
        e.Pli = Code(e.Pli, 6);
        if (e.Idem is not > 0) e.Idem = 1;
        if (e.Pages is not > 0) e.Pages = 1;
        e.FeuilleOuBobine = e.HauteurPapier is > 0 ? "F" : "B";
        return e;
    }

    // Contrôles de chaque élément (index dans la liste saisie)
    internal static List<ErreurElement> Controler(IReadOnlyList<ElementSaisi> elements, IReadOnlyList<ReferencesElement> refs)
    {
        var erreurs = new List<ErreurElement>();
        for (var i = 0; i < elements.Count; i++)
        {
            var e = elements[i];
            var r = refs[i];
            void Erreur(string zone, string message) => erreurs.Add(new(i, zone, message));
            if (e.Sorte == "" && e.Machine == "") Erreur(nameof(e.Sorte), "Indiquez au moins la sorte du papier ou la machine.");
            if (e.Sorte != "" && !r.SorteExiste) Erreur(nameof(e.Sorte), "Sorte inconnue.");
            if (e.SousSorte != "" && !r.SousSorteExiste) Erreur(nameof(e.SousSorte), "Sous-sorte inconnue pour cette sorte.");
            if (e.Papier is < 0 or > PapierNonCode) Erreur(nameof(e.Papier), "Code papier de 1 à 999 999 (999 999 : non codé).");
            else if (e.Papier is > 0 and not PapierNonCode && !r.PapierExiste) Erreur(nameof(e.Papier), "Papier inconnu.");
            if (e.Coloris != "" && !r.ColorisExiste) Erreur(nameof(e.Coloris), "Coloris inconnu.");
            if (e.Machine is not ("" or "***") && !r.MachineExiste) Erreur(nameof(e.Machine), "Machine inconnue.");
            if (e.Grammage is < 0 or > 9999) Erreur(nameof(e.Grammage), "Grammage de 0 à 9 999.");
            if (e.Poses is < 0 or > 999) Erreur(nameof(e.Poses), "Poses de 0 à 999.");
            if (e.CouleursRecto is < 0 or > 99) Erreur(nameof(e.CouleursRecto), "Couleurs de 0 à 99.");
            if (e.CouleursVerso is < 0 or > 99) Erreur(nameof(e.CouleursVerso), "Couleurs de 0 à 99.");
            if (e.GacheVariable is < 0 or > 999) Erreur(nameof(e.GacheVariable), "Gâche de 0 à 999 %.");
            if (e.GacheFixe is < 0 or > 999_999) Erreur(nameof(e.GacheFixe), "Gâche fixe de 0 à 999 999 tours.");
            if (e.NbFeuilles is < 0 or > 99) Erreur(nameof(e.NbFeuilles), "Feuilles au format de tirage de 0 à 99.");
            if (e.QuantiteElement is < 0 or > 99_999_999) Erreur(nameof(e.QuantiteElement), "Quantité de 0 à 99 999 999.");
            if (e.Fournisseur is < 0 or > 999) Erreur(nameof(e.Fournisseur), "Fournisseur de 0 à 999.");
            foreach (var (zone, valeur) in new[] { (nameof(e.LargeurFini), e.LargeurFini), (nameof(e.HauteurFini), e.HauteurFini),
                         (nameof(e.LargeurOuvert), e.LargeurOuvert), (nameof(e.HauteurOuvert), e.HauteurOuvert) })
                if (valeur is < 0 or > 9999.99m) Erreur(zone, "Format de 0 à 9 999,99 mm.");
            foreach (var (zone, valeur) in new[] { (nameof(e.LargeurTirage), e.LargeurTirage), (nameof(e.HauteurTirage), e.HauteurTirage),
                         (nameof(e.LargeurPapier), e.LargeurPapier), (nameof(e.HauteurPapier), e.HauteurPapier) })
                if (valeur is < 0 or > 9999) Erreur(zone, "Format de 0 à 9 999 mm.");
            if (e.Idem is < 1 or > 999) Erreur(nameof(e.Idem), "Éléments identiques de 1 à 999.");
            if (e.Pages is < 1 or > 999) Erreur(nameof(e.Pages), "Pages de 1 à 999.");
            if (e.Plaques is < 0 or > 99) Erreur(nameof(e.Plaques), "Plaques de 0 à 99.");
            if (e.HauteurPapier is > 0 && e.LargeurPapier is not > 0)
                Erreur(nameof(e.LargeurPapier), "Format papier : indiquez la laize avec la hauteur.");
        }
        return erreurs;
    }

}

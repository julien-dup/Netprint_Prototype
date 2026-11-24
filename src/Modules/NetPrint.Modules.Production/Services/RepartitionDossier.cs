using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Répartition des articles par planche d'un dossier (DOSREP, lot P6c ; tables ABREPE / ABREPD, fiche
// docs/production/fiches/DOSREP.md) : 15 planches (poses, code planche, forme de découpe, process), une ligne par article géré
// en stock (poses sur chaque planche) ; exemplaires et feuilles par planche ; étude d'imposition rattachée (ETU010E / ETU010D).
//   - Lignes (R4) : articles du dossier en stock (ASTK = O, sans AOPT6 = O) avec une quantité lancée, regroupés par article +
//     indice (1re ligne AB0020, quantité = somme des quantités lancées).
//   - Calculs (R8-R9) : exemplaires de l'article sur une planche = quantité × poses de la planche / poses de l'article, arrondis ;
//     feuilles = exemplaires de la planche / poses de la planche, arrondies au supérieur (ÉCART, David 24/11 : DOSREP tronquait et
//     pouvait annoncer une feuille de moins que nécessaire). ÉCART : les poses de l'article comptent
//     les 15 planches (DOSREP n'en comptait que 10, anomalie 1 ; aucune répartition n'utilise les planches 11 à 15).
//   - Contrôles (tableau de la fiche), sur les 15 planches (DOSREP ne contrôlait que les 5 affichées, anomalie 4) : poses et code
//     planche ensemble, codes planche uniques (DOS0055 ; « une forme par code », DOS0072, ne peut donc jamais servir), forme
//     obligatoire (TPOBLI), connue et non détruite (sauf 999999), poses ≤ poses de la forme (TPGEST = 1), process obligatoire et
//     connu (DOS005.PPROCES), poses de la planche = somme des poses des articles (≥ avec une étude).
//   - Seules les poses viennent de l'écran : articles, quantités, matière et emballage sont relus.
//   - Étude (R6) : connue, non soldée, pas rattachée à un autre dossier, mêmes articles que le dossier, sans article inexistant ;
//     l'étude actuelle exportée ne se remplace qu'avec confirmation ; poses, codes et formes repris de l'étude (pas les process),
//     poses figées tant qu'elle est rattachée ; étude 0 : détachée, poses, codes et formes remis à zéro.
//   - Enregistrement (R11), une transaction : textes ABPRC des process retirés supprimés, ABREPE réécrite (n° de réservation
//     gardé), ABREPD effacées et réécrites, étude détachée / rattachée.
//   - Lot P6f (repris après la remarque de David du 14/11 : la base de test ne représente pas tous les clients) :
//     matière UC et emballage saisis si DOS005.PIGNOR ≠ O (pas sur une ligne dont la réservation est entamée ou soldée), avec
//     leurs contrôles (matière connue, emballage > 1) ; réservation de la matière d'emballage (R12, ReservationEmballageDb2) ;
//     contrôle forme / BOX (DOS006.PUBOX = 1, TPOBLI, TPGEST = 1 : forme liée au BOX de la fiche de composition de la ligne,
//     FDD020) ; import d'une répartition préparée (TABREPE / TABREPD), supprimée après l'enregistrement.
// =====================================================================
public interface IRepartitionDossier
{
    Task<RepartitionLue?> LireAsync(int numero, string cle, CancellationToken ct = default);

    // Planches et poses d'une étude d'imposition ; etude = 0 : détacher. forcer : remplacer une étude exportée.
    // RegleMetierException si l'étude est refusée.
    Task<EtudeChargee> ChargerEtudeAsync(int numero, string cle, int etude, bool forcer, CancellationToken ct = default);

    // SaisieRepartitionInvalideException : erreurs par zone ; RegleMetierException : droits, dossier, modification concurrente
    Task EnregistrerAsync(int numero, string cle, SaisieRepartition saisie, string empreinte, CancellationToken ct = default);

    // Répartition préparée (TABREPE / TABREPD) chargée dans la saisie, à enregistrer ensuite (SPCHA2)
    Task<SaisieRepartition> ChargerImportAsync(int numero, string cle, CancellationToken ct = default);
}

// AvecProcess : DOS005.PPROCES ; FormeObligatoire : TPOPT1 position 8 (TPOBLI) ; PosesSelonForme : position 9 (TPGEST = 1) ;
// MatiereEditable : DOS005.PIGNOR ≠ O (matière d'emballage saisie et réservée) ; ControleBox : DOS006.PUBOX = 1
public sealed record ParametresRepartition(bool AvecProcess, bool FormeObligatoire, bool PosesSelonForme, bool MatiereEditable = false,
    bool ControleBox = false);

// EtudeDevis : étude du devis du dossier, proposée ; EtudeExportee : l'étude rattachée est exportée ; ProcessAvecTexte : process
// qui ont un texte pour ce dossier (ABPRC), supprimé si le process est retiré
public sealed record RepartitionLue(int Numero, string Cle, string Designation, bool Solde, bool Modifiable, ParametresRepartition Parametres,
    int? EtudeDevis, bool EtudeExportee, IReadOnlySet<int> ProcessAvecTexte, SaisieRepartition Saisie, string Empreinte,
    bool ImportDisponible = false);                 // répartition préparée (TABREPE) à charger

// Poses : par article + indice (CleArticle)
public sealed record EtudeChargee(int Etude, IReadOnlyList<PlancheRepartition> Planches, IReadOnlyDictionary<string, int[]> Poses);

public sealed class PlancheRepartition
{
    public int? Poses { get; set; }
    public string Code { get; set; } = "";
    public int? Forme { get; set; }
    public int? Process { get; set; }

    public PlancheRepartition Copier() => (PlancheRepartition)MemberwiseClone();
}

public sealed class LigneRepartition
{
    public int Ligne { get; set; }                     // LALIG de la 1re ligne AB0020 de l'article
    public string Article { get; set; } = "";
    public string Indice { get; set; } = "";
    public string Designation { get; set; } = "";
    public string ReferenceImprimee { get; set; } = "";
    public long Quantite { get; set; }                 // somme des quantités lancées de l'article
    public int MatiereUc { get; set; }                 // gardée telle quelle (999999 avec PIGNOR = O)
    public int EmballagePar { get; set; }
    public string LibelleMatiere { get; set; } = "";
    public bool ReservationFigee { get; set; }         // ligne de réservation entamée ou soldée : matière et emballage figés
    public int?[] Poses { get; set; } = new int?[RepartitionDossierService.Planches];

    public LigneRepartition Copier()
    {
        var l = (LigneRepartition)MemberwiseClone();
        l.Poses = (int?[])Poses.Clone();
        return l;
    }
}

public sealed class SaisieRepartition
{
    public int? Etude { get; set; }
    public bool RemplacerEtudeExportee { get; set; }   // confirmé à l'écran (F7 de DOSREP03)
    public bool DepuisImport { get; set; }             // chargée de TABREPE : la table est vidée à l'enregistrement
    public List<PlancheRepartition> Planches { get; set; } = [.. Enumerable.Range(0, RepartitionDossierService.Planches).Select(_ => new PlancheRepartition())];
    public List<LigneRepartition> Lignes { get; set; } = [];

    public SaisieRepartition Copier() => new() { Etude = Etude, RemplacerEtudeExportee = RemplacerEtudeExportee, DepuisImport = DepuisImport, Planches = [.. Planches.Select(p => p.Copier())], Lignes = [.. Lignes.Select(l => l.Copier())] };
}

// Ligne : -1 pour l'en-tête ; Planche : 0 à 14, -1 pour la saisie entière ; Zone : Poses, Code, Forme, Process
public sealed record ErreurRepartition(int Ligne, int Planche, string Zone, string Message);

public sealed class SaisieRepartitionInvalideException(IReadOnlyList<ErreurRepartition> erreurs)
    : Exception(string.Join(" ", erreurs.Select(e => e.Message)))
{
    public IReadOnlyList<ErreurRepartition> Erreurs { get; } = erreurs;
}

// Par planche : exemplaires, feuilles, poses des articles, poses vides (poses de la planche − poses des articles)
public sealed record TotauxRepartition(long[] Exemplaires, long[] Feuilles, int[] PosesArticles, int[] Vides)
{
    public long TotalExemplaires => Exemplaires.Sum();
}

// Forme de découpe : connue, détruite (FDDATD > 0), poses de la forme
internal sealed record FormeDecoupe(bool Detruite, int Poses);

internal sealed class RepartitionDossierService(RepartitionDossierDb2 donnees, SaisieEnteteDossierDb2 droits, ITiers tiers, IUtilisateurCourant utilisateur)
    : IRepartitionDossier
{
    public const int Planches = 15;
    public const int SansForme = RepartitionAutomatiqueDb2.SansForme;
    public const int MatiereIgnoree = 999_999;                  // LDMATU quand DOS005.PIGNOR = O (matière d'emballage ignorée)

    public async Task<RepartitionLue?> LireAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lu = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), await tiers.RepresentantImposeAsync(ct), ct);
        if (lu is null) return null;
        var modifiable = !lu.Solde && await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct);
        return lu with { Modifiable = modifiable, Empreinte = Empreinte(lu.Saisie) };
    }

    public async Task<EtudeChargee> ChargerEtudeAsync(int numero, string cle, int etude, bool forcer, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var c = UrlsProduction.CleLue(cle);
        var lu = await donnees.LireAsync(u.Societe, numero, c, await tiers.RepresentantImposeAsync(ct), ct)
                 ?? throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus ou ne vous est pas accessible.");
        if (lu.EtudeExportee && (lu.Saisie.Etude ?? 0) != etude && !forcer)
            throw new RegleMetierException($"L'étude {lu.Saisie.Etude} rattachée est exportée : confirmez pour la remplacer.");
        if (etude == 0) return new EtudeChargee(0, [], new Dictionary<string, int[]>());
        var e = await VerifierEtudeAsync(u.Societe, numero, c, etude, lu, ct);
        return new EtudeChargee(etude, e.Planches, e.Poses);
    }

    // Étude acceptable pour le dossier (DOSREP03) : connue, non soldée, libre ou à ce dossier, sans article inexistant, mêmes articles
    private async Task<RepartitionDossierDb2.EtudeImposition> VerifierEtudeAsync(int societe, int numero, string c, int etude, RepartitionLue lu,
        CancellationToken ct)
    {
        var e = await donnees.EtudeAsync(societe, etude, ct) ?? throw new RegleMetierException($"L'étude {etude} n'existe pas.");
        if (e.Soldee) throw new RegleMetierException($"L'étude {etude} est soldée.");
        if (e.Dossier != 0 && (e.Dossier != numero || e.CleDossier != c))
            throw new RegleMetierException($"L'étude {etude} est rattachée au dossier {e.Dossier:00000}/{e.CleDossier}.");
        if (e.ArticleInexistant) throw new RegleMetierException($"L'étude {etude} contient un article inexistant.");
        var dossier = lu.Saisie.Lignes.Select(l => CleArticle(l.Article, l.Indice)).ToHashSet();
        if (!dossier.SetEquals(e.Poses.Keys))
            throw new RegleMetierException($"Les articles de l'étude {etude} ne sont pas ceux du dossier.");
        return e;
    }

    public async Task EnregistrerAsync(int numero, string cle, SaisieRepartition saisie, string empreinte, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.");
        var representant = await tiers.RepresentantImposeAsync(ct);
        var c = UrlsProduction.CleLue(cle);
        var lu = await donnees.LireAsync(u.Societe, numero, c, representant, ct)
                 ?? throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus ou ne vous est pas accessible.");
        var saisies = Normaliser(saisie);
        if (saisies.Lignes.Count != lu.Saisie.Lignes.Count || saisies.Lignes.Zip(lu.Saisie.Lignes).Any(x => x.First.Ligne != x.Second.Ligne))
            throw new RegleMetierException("Les articles du dossier ont changé depuis l'ouverture : rechargez la répartition.");
        // Seules les poses sont prises de l'écran
        var s = new SaisieRepartition
        {
            Etude = saisies.Etude, Planches = saisies.Planches, DepuisImport = saisies.DepuisImport,
            Lignes = [.. lu.Saisie.Lignes.Zip(saisies.Lignes, (l, e) =>
            {
                var x = l.Copier();
                x.Poses = e.Poses;
                if (lu.Parametres.MatiereEditable && !l.ReservationFigee) (x.MatiereUc, x.EmballagePar) = (e.MatiereUc, e.EmballagePar);
                return x;
            })],
        };
        if (s.Etude != lu.Saisie.Etude)
        {
            if (lu.EtudeExportee && !saisie.RemplacerEtudeExportee)
                throw new RegleMetierException($"L'étude {lu.Saisie.Etude} rattachée est exportée : confirmez pour la remplacer.");
            if (s.Etude is { } nouvelle) await VerifierEtudeAsync(u.Societe, numero, c, nouvelle, lu, ct);
        }
        var formes = await donnees.FormesAsync(u.Societe, s.Planches.Where(p => p.Forme is > 0 and not SansForme).Select(p => p.Forme!.Value), ct);
        var process = lu.Parametres.AvecProcess
            ? await donnees.ProcessAsync(u.Societe, s.Planches.Where(p => p.Process is > 0).Select(p => p.Process!.Value), ct)
            : new HashSet<int>();
        var matieres = lu.Parametres.MatiereEditable
            ? await donnees.MatieresAsync(u.Societe, s.Lignes.Where(l => l.MatiereUc is > 1 and not MatiereIgnoree).Select(l => l.MatiereUc), ct)
            : null;
        var (boxes, liens) = lu.Parametres is { ControleBox: true, FormeObligatoire: true, PosesSelonForme: true }
            ? await donnees.BoxAsync(u.Societe, numero, c, s.Planches.Where(p => p.Forme is > 0 and not SansForme).Select(p => p.Forme!.Value), ct)
            : (null, null);
        var erreurs = Controler(s, lu.Parametres, formes, process, matieres, boxes, liens);
        if (erreurs.Count > 0) throw new SaisieRepartitionInvalideException(erreurs);
        await donnees.EnregistrerAsync(u.Societe, numero, c, s, Calculer(s), ProcessRetires(lu.Saisie, s), empreinte, Empreinte, representant, ct);
    }

    public async Task<SaisieRepartition> ChargerImportAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var c = UrlsProduction.CleLue(cle);
        var lu = await donnees.LireAsync(u.Societe, numero, c, await tiers.RepresentantImposeAsync(ct), ct)
                 ?? throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus ou ne vous est pas accessible.");
        if (lu.Saisie.Etude is { } etude)
            throw new RegleMetierException($"L'étude {etude} est rattachée : détachez-la avant de reprendre la répartition préparée.");
        return await donnees.ImportAsync(u.Societe, numero, c, lu.Saisie, ct)
               ?? throw new RegleMetierException("Aucune répartition préparée (TABREPE) pour ce dossier.");
    }

    internal static string CleArticle(string article, string indice) => $"{article.Trim()}|{indice.Trim()}";

    internal static string Empreinte(SaisieRepartition s) => string.Join("§",
        [$"{s.Etude}", .. s.Planches.Select(p => $"{p.Poses}|{p.Code}|{p.Forme}|{p.Process}"),
            .. s.Lignes.Select(l => $"{l.Ligne}|{l.Article}|{l.Indice}|{l.Quantite}|{l.MatiereUc}|{l.EmballagePar}|{string.Join(",", l.Poses)}")]);

    internal static SaisieRepartition Normaliser(SaisieRepartition saisie)
    {
        var s = saisie.Copier();
        static int? Nul(int? v) => v is null or 0 ? null : v;
        if (s.Etude == 0) s.Etude = null;
        foreach (var p in s.Planches)
        {
            p.Poses = Nul(p.Poses);
            p.Code = (p.Code ?? "").Trim().ToUpperInvariant();
            p.Forme = Nul(p.Forme);
            p.Process = Nul(p.Process);
        }
        foreach (var l in s.Lignes)
            for (var n = 0; n < Planches; n++) l.Poses[n] = Nul(l.Poses[n]);
        return s;
    }

    // Exemplaires, feuilles et poses par planche (CalcDet / CalcTot)
    public static TotauxRepartition Calculer(SaisieRepartition s)
    {
        var exemplaires = new long[Planches];
        var feuilles = new long[Planches];
        var posesArticles = new int[Planches];
        var vides = new int[Planches];
        foreach (var l in s.Lignes)
        {
            var posesArticle = l.Poses.Sum(p => p ?? 0);
            for (var n = 0; n < Planches; n++)
            {
                var p = l.Poses[n] ?? 0;
                posesArticles[n] += p;
                if (posesArticle > 0 && p > 0)
                    exemplaires[n] += (long)Math.Round((decimal)l.Quantite * p / posesArticle, MidpointRounding.AwayFromZero);
            }
        }
        for (var n = 0; n < Planches; n++)
        {
            var poses = s.Planches[n].Poses ?? 0;
            if (poses > 0) feuilles[n] = (exemplaires[n] + poses - 1) / poses;   // arrondi au supérieur
            vides[n] = poses - posesArticles[n];
        }
        return new TotauxRepartition(exemplaires, feuilles, posesArticles, vides);
    }

    // Process retirés de l'en-tête (leur texte ABPRC du dossier est supprimé à l'enregistrement)
    public static IReadOnlySet<int> ProcessRetires(SaisieRepartition avant, SaisieRepartition apres)
    {
        var gardes = apres.Planches.Where(p => p.Process is > 0).Select(p => p.Process!.Value).ToHashSet();
        return avant.Planches.Where(p => p.Process is > 0 && !gardes.Contains(p.Process.Value)).Select(p => p.Process!.Value).ToHashSet();
    }

    // matieres : matières connues (C000F) ; boxes : BOX de la fiche de composition par ligne (AFC020) ; liens : forme / BOX (FDD020)
    internal static List<ErreurRepartition> Controler(SaisieRepartition s, ParametresRepartition parametres,
        IReadOnlyDictionary<int, FormeDecoupe> formes, IReadOnlySet<int> process, IReadOnlySet<int>? matieres = null,
        IReadOnlyDictionary<int, string>? boxes = null, IReadOnlySet<(string Box, int Forme)>? liens = null)
    {
        var e = new List<ErreurRepartition>();
        var totaux = Calculer(s);
        for (var n = 0; n < Planches; n++)
        {
            var p = s.Planches[n];
            void Erreur(string zone, string message) => e.Add(new(-1, n, zone, message));
            var poses = p.Poses ?? 0;
            if (poses is < 0 or > 999) Erreur(nameof(p.Poses), "Poses de 0 à 999.");
            else if (poses > 0 && p.Code == "") Erreur(nameof(p.Code), "Code planche obligatoire avec des poses.");
            else if (poses == 0 && p.Code != "") Erreur(nameof(p.Poses), "Poses obligatoires avec un code planche.");
            if (p.Code.Length > 3) Erreur(nameof(p.Code), "Code planche de 3 caractères au plus.");
            if (p.Code != "" && s.Planches.Take(n).Any(x => x.Code == p.Code))
                Erreur(nameof(p.Code), "Ce code planche est déjà sur une autre planche.");
            if (p.Forme is { } forme && forme != SansForme)
            {
                if (!formes.TryGetValue(forme, out var fd) || fd.Detruite) Erreur(nameof(p.Forme), "Forme de découpe inconnue ou détruite.");
                else if (parametres.PosesSelonForme && poses > fd.Poses) Erreur(nameof(p.Poses), $"Plus de poses que la forme ({fd.Poses}).");
            }
            else if (p.Forme is null && poses > 0 && parametres.FormeObligatoire) Erreur(nameof(p.Forme), "Forme de découpe obligatoire.");
            if (parametres.AvecProcess)
            {
                if (p.Process is { } pr && !process.Contains(pr)) Erreur(nameof(p.Process), "Process inconnu.");
                else if (p.Process is null && poses > 0) Erreur(nameof(p.Process), "Process obligatoire.");
            }
            // Cohérence des poses (DOS0054)
            if (s.Etude is null && poses != totaux.PosesArticles[n])
                Erreur(nameof(p.Poses), $"Les articles ont {totaux.PosesArticles[n]} poses sur cette planche.");
            else if (s.Etude is not null && poses < totaux.PosesArticles[n])
                Erreur(nameof(p.Poses), $"Moins de poses que les articles ({totaux.PosesArticles[n]}).");
        }
        for (var i = 0; i < s.Lignes.Count; i++)
        {
            var l = s.Lignes[i];
            for (var n = 0; n < Planches; n++)
                if (l.Poses[n] is < 0 or > 999) e.Add(new(i, n, "Poses", "Poses de 0 à 999."));
            // Matière UC et emballage (lignes non figées par leur réservation)
            if (parametres.MatiereEditable && !l.ReservationFigee && matieres is not null)
            {
                if (l.MatiereUc != MatiereIgnoree && l.MatiereUc <= 1) e.Add(new(i, -1, "Matiere", "Matière UC obligatoire (999999 : aucune)."));
                else if (l.MatiereUc != MatiereIgnoree && !matieres.Contains(l.MatiereUc)) e.Add(new(i, -1, "Matiere", "Matière UC inconnue."));
                if (l.MatiereUc != MatiereIgnoree && l.EmballagePar <= 1) e.Add(new(i, -1, "Emballage", "Emballage par : plus de 1 avec une matière."));
            }
            // Forme liée au BOX de la fiche de composition de la ligne (DOS0071)
            if (boxes is not null && liens is not null)
                for (var n = 0; n < Planches; n++)
                    if (l.Poses[n] is > 0 && s.Planches[n].Forme is { } forme and > 0 and not SansForme
                        && !(boxes.TryGetValue(l.Ligne, out var box) && liens.Contains((box, forme))))
                        e.Add(new(i, n, "Poses", $"La forme {forme} n'est pas liée au BOX de la fiche de composition de l'article."));
        }
        return e;
    }
}

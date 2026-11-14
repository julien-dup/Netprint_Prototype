using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Fiche de composition d'un article (AFC010, lot P7e ; table AFC010), ouverte depuis l'outillage d'un dossier (option F de
// DOSAFC) quand l'outillage est porté par la fiche (DOS006.PUBOX = 1). Zones : client, statut (code statistique A1, A2 ou A3
// selon le 8e caractère de DOS005.PDDEVT), recto seul (O / N), noms de CTP recto / verso (FCTPR / FCTPV, ou FCTPRF / FCTPVF si
// DOS006.PACTP = O), fiche de référence, découpe, 2 lignes de désignation, 6 lignes d'observation.
// Fiche absente : proposée depuis l'article (client AGEN / ACLI, statut ASTA1-3) ; avec PACTP = O, noms de CTP proposés d'après le
// dernier dossier de la fiche dont le type de production est 7 (« fiche_dossierclé_R » / « _V »).
// Contrôles (SPCTR2) : client connu, statut connu de sa table, recto seul O ou N, fiche de référence existante.
// Enregistrement : création ou mise à jour en une transaction (le RPG verrouillait l'enregistrement pendant la saisie et
// répondait « fiche verrouillée » : ici, contrôle d'empreinte).
// =====================================================================
public interface IFicheComposition
{
    Task<FicheCompositionLue?> LireAsync(int numero, string cle, string article, string indice, CancellationToken ct = default);

    // fiche : n° ouvert (refus si l'article a changé de fiche entre-temps)
    Task EnregistrerAsync(int numero, string cle, string article, string indice, int fiche, SaisieFicheComposition saisie, string empreinte,
        CancellationToken ct = default);
}

public sealed record FicheCompositionLue(int Fiche, string Article, string Indice, string DesignationArticle, bool Existe, bool Solde, bool Modifiable,
    bool CtpFichiers, string TableStatut, string NomClient, SaisieFicheComposition Saisie, string Empreinte);

public sealed class SaisieFicheComposition
{
    public const int Observations = 6;

    public int? CompteGeneral { get; set; }
    public int? CompteClient { get; set; }
    public string Statut { get; set; } = "";
    public bool RectoSeul { get; set; }
    public string CtpRecto { get; set; } = "";             // FCTPR
    public string CtpVerso { get; set; } = "";             // FCTPV
    public string CtpRectoFichier { get; set; } = "";      // FCTPRF (PACTP = O)
    public string CtpVersoFichier { get; set; } = "";      // FCTPVF
    public int? FicheReference { get; set; }
    public string Decoupe { get; set; } = "";
    public string Designation1 { get; set; } = "";
    public string Designation2 { get; set; } = "";
    public string[] Observation { get; set; } = [.. Enumerable.Repeat("", Observations)];

    public SaisieFicheComposition Copier()
    {
        var s = (SaisieFicheComposition)MemberwiseClone();
        s.Observation = [.. Observation];
        return s;
    }
}

public sealed record ErreurFiche(string Zone, string Message);

public sealed class SaisieFicheInvalideException(IReadOnlyList<ErreurFiche> erreurs) : Exception(string.Join(" ", erreurs.Select(e => e.Message)))
{
    public IReadOnlyList<ErreurFiche> Erreurs { get; } = erreurs;
}

internal sealed record ReferencesFiche(bool ClientExiste, bool StatutExiste, bool FicheReferenceExiste);

internal sealed class FicheCompositionService(FicheCompositionDb2 donnees, SaisieEnteteDossierDb2 droits, ITiers tiers, IUtilisateurCourant utilisateur)
    : IFicheComposition
{
    public async Task<FicheCompositionLue?> LireAsync(int numero, string cle, string article, string indice, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lu = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), UrlsProduction.CodeLu(article), UrlsProduction.CodeLu(indice),
            await tiers.RepresentantImposeAsync(ct), ct);
        if (lu is null) return null;
        var modifiable = !lu.Solde && await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct);
        return lu with { Modifiable = modifiable, Empreinte = Empreinte(lu.Saisie, lu.Existe) };
    }

    public async Task EnregistrerAsync(int numero, string cle, string article, string indice, int fiche, SaisieFicheComposition saisie, string empreinte,
        CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les fiches de composition.");
        var (a, i) = (UrlsProduction.CodeLu(article), UrlsProduction.CodeLu(indice));
        var lu = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), a, i, await tiers.RepresentantImposeAsync(ct), ct)
                 ?? throw new RegleMetierException("L'article n'a pas de fiche de composition sur ce dossier, ou le dossier n'est pas accessible.");
        if (lu.Solde) throw new RegleMetierException("Le dossier est soldé : la fiche de composition ne se modifie plus depuis ce dossier.");
        if (lu.Fiche != fiche)
            throw new RegleMetierException($"L'article a changé de fiche de composition ({fiche} → {lu.Fiche}) depuis l'ouverture : rechargez-la.");
        var s = Normaliser(saisie);
        var erreurs = Controler(s, await donnees.VerifierAsync(u.Societe, lu.TableStatut, s, ct), fiche);
        if (erreurs.Count > 0) throw new SaisieFicheInvalideException(erreurs);
        await donnees.EnregistrerAsync(u.Societe, lu.Fiche, s, lu.CtpFichiers, empreinte, x => Empreinte(x.Saisie, x.Existe), ct);
    }

    internal static string Empreinte(SaisieFicheComposition s, bool existe) => string.Join("|", existe, s.CompteGeneral, s.CompteClient, s.Statut,
        s.RectoSeul, s.CtpRecto, s.CtpVerso, s.CtpRectoFichier, s.CtpVersoFichier, s.FicheReference, s.Decoupe, s.Designation1, s.Designation2,
        string.Join("¤", s.Observation));

    internal static SaisieFicheComposition Normaliser(SaisieFicheComposition saisie)
    {
        static string T(string? v) => (v ?? "").Trim();
        var s = saisie.Copier();
        (s.Statut, s.CtpRecto, s.CtpVerso, s.CtpRectoFichier, s.CtpVersoFichier, s.Decoupe, s.Designation1, s.Designation2) =
            (T(s.Statut).ToUpperInvariant(), T(s.CtpRecto), T(s.CtpVerso), T(s.CtpRectoFichier), T(s.CtpVersoFichier), T(s.Decoupe), T(s.Designation1),
             T(s.Designation2));
        s.Observation = [.. Enumerable.Range(0, SaisieFicheComposition.Observations).Select(n => n < saisie.Observation.Length ? T(saisie.Observation[n]) : "")];
        if (s.FicheReference == 0) s.FicheReference = null;
        return s;
    }

    internal static List<ErreurFiche> Controler(SaisieFicheComposition s, ReferencesFiche refs, int fiche = 0)
    {
        var erreurs = new List<ErreurFiche>();
        if (s.CompteGeneral is not > 0 || s.CompteClient is not > 0) erreurs.Add(new("Client", "Indiquez le client (compte général et auxiliaire)."));
        else if (!refs.ClientExiste) erreurs.Add(new("Client", "Client inconnu."));
        if (s.Statut == "") erreurs.Add(new("Statut", "Indiquez le statut."));
        else if (!refs.StatutExiste) erreurs.Add(new("Statut", "Statut inconnu."));
        if (s.FicheReference is > 0 && s.FicheReference == fiche) erreurs.Add(new("FicheReference", "Une fiche ne peut pas être sa propre référence."));
        else if (s.FicheReference is > 0 && !refs.FicheReferenceExiste) erreurs.Add(new("FicheReference", "Fiche de référence inconnue."));
        foreach (var (zone, valeur, n) in new[] { ("Ctp", s.CtpRecto, 25), ("Ctp", s.CtpVerso, 25), ("Ctp", s.CtpRectoFichier, 25),
                     ("Ctp", s.CtpVersoFichier, 25), ("Decoupe", s.Decoupe, 25), ("Designation", s.Designation1, 40), ("Designation", s.Designation2, 40) })
            if (valeur.Length > n) erreurs.Add(new(zone, $"Zone limitée à {n} caractères."));
        if (s.Observation.Any(o => o.Length > 40)) erreurs.Add(new("Observation", "Les observations font 40 caractères au plus."));
        if (s.Statut.Length > 3) erreurs.Add(new("Statut", "Le statut fait 3 caractères au plus."));
        return erreurs;
    }

    // Noms de CTP proposés (PACTP = O) : fiche sur 6 + « _ » + dossier sur 5 + clé + « _R » / « _V »
    internal static (string Recto, string Verso) NomsCtp(int fiche, int dossier, string cle) =>
        ($"{fiche:000000}_{dossier:00000}{cle}_R", $"{fiche:000000}_{dossier:00000}{cle}_V");
}

using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Texte libre d'un dossier de fabrication (DOS596, lot P4a ; AB0014) : lignes de 74 caractères, chacune en gras ou non
// (F14DB « double brillance », options GR / NO de l'écran) ; ajout, insertion, suppression de lignes ; texte collé découpé
// en lignes de 74 caractères (aux espaces quand c'est possible).
//   - Enregistrement (SPVAL) : lignes réécrites (numérotées de 1 à n), lignes vides de la fin retirées ; historique DOS040
//     « TX » si le dossier date d'avant le jour. Une transaction ; refus si le dossier est soldé ou si le texte a changé depuis
//     la lecture. Droits : modification de DOS500C (AOPT03), comme les éléments.
//   - Mesuré depuis 2025 : 2 933 modifications sur 1 955 dossiers (le chapitre le plus modifié après l'en-tête et les livraisons).
//   - Texte proposé (lot P4f, SPCRE) quand le dossier n'a pas encore de texte : texte libre du devis, sinon canevas du
//     chapitre 9 décodé (PropositionTexteLibre) ; affiché à l'écran, rien n'est écrit avant l'enregistrement ; « Reprendre le
//     canevas » refait la proposition (F13 Rechargement, avec confirmation si le texte n'est pas vide : anomalie 11).
//   - F17 corps de l'ARC (ARC105F chapitre 3, fabrications simples) et F18 corps de l'offre (lot P4e).
//   - Non repris : nombre de lignes par page mémorisé par profil (PREF01).
// =====================================================================
public interface ITexteLibreDossier
{
    Task<TexteLibreLu?> LireAsync(int numero, string cle, CancellationToken ct = default);

    // RegleMetierException : droits, dossier soldé, texte modifié entre-temps, trop de lignes
    Task EnregistrerAsync(int numero, string cle, IReadOnlyList<LigneTexte> lignes, string empreinte, CancellationToken ct = default);

    // F17 : corps de l'ARC du dossier (ARC105F, chapitre 3) ; F18 : corps de l'offre du devis du dossier (OFFRE.CORPSTXT, lignes
    // vides ignorées). Lignes à mettre à la place du texte, enregistrées ensuite comme une saisie. Liste vide : rien à reprendre.
    Task<IReadOnlyList<LigneTexte>> CorpsArcAsync(int numero, string cle, CancellationToken ct = default);
    Task<IReadOnlyList<LigneTexte>> CorpsOffreAsync(int numero, string cle, CancellationToken ct = default);

    // F13 / création (SPCRE) : texte libre du devis, sinon canevas du chapitre 9 décodé ; rien n'est écrit
    Task<PropositionTexte> PropositionAsync(int numero, string cle, CancellationToken ct = default);
}

public sealed record LigneTexte(string Texte, bool Gras);

public enum OrigineProposition { Aucune, Devis, Canevas }

// Texte proposé à un dossier sans texte libre (lot P4f)
public sealed record PropositionTexte(OrigineProposition Origine, IReadOnlyList<LigneTexte> Lignes);

// Proposition : renseignée quand le dossier n'a pas de texte libre et qu'il est modifiable
public sealed record TexteLibreLu(int Numero, string Cle, TypeDossier Type, string Designation, bool Solde, bool Modifiable,
    IReadOnlyList<LigneTexte> Lignes, string Empreinte, PropositionTexte? Proposition = null);

internal sealed class TexteLibreDossierService(TexteLibreDossierDb2 donnees, PropositionTexteLibreDb2 proposition, SaisieEnteteDossierDb2 droits,
    ITiers tiers, IUtilisateurCourant utilisateur, Microsoft.Extensions.Logging.ILogger<TexteLibreDossierService> journal) : ITexteLibreDossier
{
    public const int Largeur = 74;          // F14TXT
    public const int MaximumLignes = 999;   // F14LIG (3,0)

    public async Task<TexteLibreLu?> LireAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var representant = await tiers.RepresentantImposeAsync(ct);
        var lu = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), representant, ct);
        if (lu is null) return null;
        var modifiable = !lu.Solde && await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct);
        PropositionTexte? propose = null;
        if (modifiable && lu.Lignes.Count == 0)
            try { propose = await ProposerAsync(u.Societe, numero, cle, representant, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // La proposition est un confort : sans elle, le texte libre s'ouvre vide et reste saisissable
                Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(journal, ex, "Proposition du texte libre du dossier {Numero}/{Cle} impossible", numero, cle);
            }
        return lu with { Modifiable = modifiable, Empreinte = Empreinte(lu.Lignes), Proposition = propose };
    }

    public async Task<PropositionTexte> PropositionAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await ProposerAsync(u.Societe, numero, cle, await tiers.RepresentantImposeAsync(ct), ct)
               ?? throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus ou ne vous est pas accessible.");
    }

    private async Task<PropositionTexte?> ProposerAsync(int societe, int numero, string cle, int? representant, CancellationToken ct)
    {
        var lues = await proposition.LireAsync(societe, numero, UrlsProduction.CleLue(cle), representant, ct);
        return lues is null ? null : PropositionTexteLibre.Proposer(lues, DateOnly.FromDateTime(DateTime.Today));
    }

    public async Task EnregistrerAsync(int numero, string cle, IReadOnlyList<LigneTexte> lignes, string empreinte, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.");
        var propres = Normaliser(lignes);
        if (propres.Count > MaximumLignes) throw new RegleMetierException($"Le texte libre a au plus {MaximumLignes} lignes.");
        await donnees.EnregistrerAsync(u.Societe, u.Profil, numero, UrlsProduction.CleLue(cle), propres, empreinte, Empreinte,
            await tiers.RepresentantImposeAsync(ct), ct);
    }

    public async Task<IReadOnlyList<LigneTexte>> CorpsArcAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return Normaliser(await donnees.CorpsArcAsync(u.Societe, numero, UrlsProduction.CleLue(cle), await tiers.RepresentantImposeAsync(ct), ct)
            ?? throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus ou ne vous est pas accessible."));
    }

    public async Task<IReadOnlyList<LigneTexte>> CorpsOffreAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var texte = await donnees.CorpsOffreAsync(u.Societe, numero, UrlsProduction.CleLue(cle), await tiers.RepresentantImposeAsync(ct), ct)
                    ?? throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus ou ne vous est pas accessible.");
        return LignesOffre(texte);
    }

    // SPOFR : texte coupé aux fins de ligne puis en lignes de 74 caractères ; les morceaux d'un caractère ou moins sont ignorés
    // (lignes vides comprises), comme le RPG
    internal static List<LigneTexte> LignesOffre(string texte) =>
        [.. Decouper(texte.Replace("\t", " ")).Where(l => l.TrimEnd().Length > 1).Select(l => new LigneTexte(l, false))];

    internal static string Empreinte(IEnumerable<LigneTexte> lignes) => string.Join("\n", lignes.Select(l => (l.Gras ? "*" : " ") + l.Texte));

    // Lignes coupées à 74 caractères (les plus longues sont redécoupées), fins de ligne retirées, lignes vides de la fin retirées
    internal static List<LigneTexte> Normaliser(IReadOnlyList<LigneTexte> lignes)
    {
        var resultat = new List<LigneTexte>();
        foreach (var l in lignes)
            foreach (var morceau in Decouper((l.Texte ?? "").Replace("\t", " ").TrimEnd()))
                resultat.Add(new LigneTexte(morceau, l.Gras));
        while (resultat.Count > 0 && resultat[^1].Texte == "") resultat.RemoveAt(resultat.Count - 1);
        return resultat;
    }

    // Texte collé ou ligne trop longue : lignes de 74 caractères au plus, coupées au dernier espace après le retrait si possible
    // (sinon coupées net) ; retours chariot et NEL (U+0085) comme RecopieFicheProduitDb2.DecouperTexte
    internal static IEnumerable<string> Decouper(string texte)
    {
        foreach (var ligne in texte.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\u0085', '\n').Split('\n'))
        {
            var reste = ligne.TrimEnd();
            if (reste == "") { yield return ""; continue; }
            var retrait = reste.Length - reste.TrimStart().Length;
            while (reste.Length > Largeur)
            {
                var coupe = reste.LastIndexOf(' ', Largeur);
                if (coupe <= retrait) coupe = Largeur;
                retrait = 0;
                yield return reste[..coupe].TrimEnd();
                reste = reste[coupe..].TrimStart();
            }
            yield return reste;
        }
    }
}

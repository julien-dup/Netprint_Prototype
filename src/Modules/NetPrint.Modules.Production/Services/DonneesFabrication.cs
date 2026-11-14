using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Données de fabrication d'un dossier (DOS570, lot P4b) :
//   - constantes AB007 : paquetage par (F7EMBP), emballage cartons par (F7CART), sous kraft, thermo, mise sur palette (O/N),
//     autres (F7DIV) ; foliotage à partir de (AB001.CCFOLI) ; à l'enregistrement, AB001.CCEMBP = cartons par, sinon paquetage par ;
//   - variables AB0071 (F7LB01 à F7LB24, 25 caractères) : libellés et caractère obligatoire de la nature de dossier (DOS020 de
//     AA0009.TNATD de la catégorie) ; une variable sans libellé n'est pas montrée.
//   - Contrôles (SPCTL) : nombres positifs ; sous kraft et thermo exclusifs ; kraft ou thermo sans « autres » ; variables
//     obligatoires renseignées (ÉCART : seulement celles qui ont un libellé ; le RPG contrôlait aussi une variable obligatoire
//     sans libellé, cachée à l'écran donc impossible à renseigner). Valeurs par défaut d'un dossier sans AB007 : cartons par = CCEMBP, O/N à N.
//   - Enregistrement (SPVAL) : une transaction, refus si soldé ou modifié entre-temps ; historique DOS040 « FA ».
//   - Mesuré depuis 2025 : 2 400 modifications sur 1 863 dossiers ; variables renseignées (sociétés 9 et 22), cartons par
//     (société 22) ; kraft, thermo, palette, autres, foliotage presque jamais.
// =====================================================================
public interface IDonneesFabrication
{
    Task<DonneesFabricationLues?> LireAsync(int numero, string cle, CancellationToken ct = default);

    // SaisieDonneesFabricationInvalideException : zones en erreur ; RegleMetierException : droits, soldé, modification concurrente
    Task EnregistrerAsync(int numero, string cle, DonneesFabricationSaisie saisie, string empreinte, CancellationToken ct = default);
}

public sealed record VariableFabrication(int Rang, string Libelle, bool Obligatoire);

public sealed record DonneesFabricationLues(int Numero, string Cle, TypeDossier Type, string Designation, bool Solde, bool Modifiable,
    string Nature, IReadOnlyList<VariableFabrication> Variables, DonneesFabricationSaisie Saisie, string Empreinte);

public sealed class DonneesFabricationSaisie
{
    public const int NombreVariables = 24;

    public long? PaquetagePar { get; set; }      // F7EMBP
    public long? CartonsPar { get; set; }        // F7CART
    public bool SousKraft { get; set; }          // F7KRAF
    public bool Thermo { get; set; }             // F7THER
    public bool Palette { get; set; }            // F7PALT
    public string Autres { get; set; } = "";     // F7DIV (20)
    public long? Foliotage { get; set; }         // AB001.CCFOLI
    public string[] Variables { get; set; } = new string[NombreVariables];   // F7LB01..24 (25)

    public DonneesFabricationSaisie Copier()
    {
        var c = (DonneesFabricationSaisie)MemberwiseClone();
        c.Variables = [.. Variables];
        return c;
    }
}

public sealed class SaisieDonneesFabricationInvalideException(IReadOnlyDictionary<string, string> erreurs)
    : Exception(string.Join(" ", erreurs.Values))
{
    public IReadOnlyDictionary<string, string> Erreurs { get; } = erreurs;
}

internal sealed class DonneesFabricationService(DonneesFabricationDb2 donnees, SaisieEnteteDossierDb2 droits, ITiers tiers, IUtilisateurCourant utilisateur)
    : IDonneesFabrication
{
    public async Task<DonneesFabricationLues?> LireAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lu = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), await tiers.RepresentantImposeAsync(ct), ct);
        if (lu is null) return null;
        var modifiable = !lu.Solde && await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct);
        return lu with { Modifiable = modifiable, Empreinte = Empreinte(lu.Saisie) };
    }

    public async Task EnregistrerAsync(int numero, string cle, DonneesFabricationSaisie saisie, string empreinte, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.");
        var representant = await tiers.RepresentantImposeAsync(ct);
        var lu = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), representant, ct, avecSaisie: false)
                 ?? throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus ou ne vous est pas accessible.");
        var s = Normaliser(saisie);
        var erreurs = Controler(s, lu.Variables);
        if (erreurs.Count > 0) throw new SaisieDonneesFabricationInvalideException(erreurs);
        await donnees.EnregistrerAsync(u.Societe, u.Profil, numero, UrlsProduction.CleLue(cle), s, empreinte, Empreinte, representant, ct);
    }

    internal static string Empreinte(DonneesFabricationSaisie s) => string.Join("|", s.PaquetagePar, s.CartonsPar, s.SousKraft, s.Thermo, s.Palette,
        s.Autres, s.Foliotage, string.Join("§", s.Variables));

    internal static DonneesFabricationSaisie Normaliser(DonneesFabricationSaisie saisie)
    {
        var s = saisie.Copier();
        static string Coupe(string? v, int n)
        {
            var t = (v ?? "").Trim();
            return t.Length > n ? t[..n] : t;
        }
        s.Autres = Coupe(s.Autres, 20);
        s.Variables = [.. Enumerable.Range(0, DonneesFabricationSaisie.NombreVariables).Select(i => Coupe(i < saisie.Variables.Length ? saisie.Variables[i] : "", 25))];
        return s;
    }

    // Zones en erreur (nom de la zone, ou « Variable{rang} ») → message
    internal static Dictionary<string, string> Controler(DonneesFabricationSaisie s, IReadOnlyList<VariableFabrication> variables)
    {
        var e = new Dictionary<string, string>();
        foreach (var (zone, valeur) in new[] { (nameof(s.PaquetagePar), s.PaquetagePar), (nameof(s.CartonsPar), s.CartonsPar), (nameof(s.Foliotage), s.Foliotage) })
            if (valeur is < 0 or > 99_999_999) e[zone] = "Nombre de 0 à 99 999 999.";
        if (s.SousKraft && s.Thermo) e[nameof(s.Thermo)] = "Sous kraft ou thermo, pas les deux.";
        else if ((s.SousKraft || s.Thermo) && s.Autres != "") e[nameof(s.Autres)] = "Pas d'autre emballage avec un emballage sous kraft ou thermo.";
        foreach (var v in variables.Where(v => v.Obligatoire && s.Variables[v.Rang - 1] == ""))
            e[$"Variable{v.Rang}"] = $"« {v.Libelle} » est obligatoire.";
        return e;
    }
}

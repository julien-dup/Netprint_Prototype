using Microsoft.Extensions.Configuration;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Droits;

namespace NetPrint.Tests.Droits;

// Outil de preuve d'équivalence entre le service de droits (position « Ancien ») et les anciennes tables PRT000P1, AI00F et
// B000F, réutilisé par les tests de chaque module converti.
// Fichier partagé : il est dans NetPrint.Noyau.Tests et lié (<Compile Include=... Link=...>) dans les projets de tests des modules,
// qui ne peuvent pas se référencer entre eux. Il ne dépend que de IConfiguration (jamais de BaseDeTest, propre à chaque projet).
// Lecture seule : trois requêtes SELECT, rien n'est écrit.
//
// La réponse de référence est écrite ici, une fois pour toutes, sans réutiliser le code testé (ni DroitsProgrammesDb2, ni
// SourceDroitsAncienne) : pour (programme, profil), la ligne PRT000P1 dont AUSR est le profil ; sinon la ligne dont AUSR est à
// blanc et dont AGROUP est le groupe du profil (AI00F.AGROUP pour RPRF = profil) ; sinon aucune ligne. « ** » = interdit.
public sealed class EquivalenceAncienne
{
    private sealed record Ligne(string Programme, string Utilisateur, string Groupe, IReadOnlyList<string> Options);

    // (programme, AUSR) -> lignes personnelles ; (programme, AGROUP) -> lignes de groupe (AUSR à blanc)
    private readonly Dictionary<(string, string), List<Ligne>> _personnelles = new();
    private readonly Dictionary<(string, string), List<Ligne>> _groupes = new();
    private readonly Dictionary<string, HashSet<string>> _groupesDuProfil = new(StringComparer.Ordinal);
    private readonly List<Ligne> _toutes = [];

    private EquivalenceAncienne() { }

    public IReadOnlyList<string> Programmes { get; private set; } = [];

    public static async Task<EquivalenceAncienne> ChargerAsync(IConfiguration config, params string[] programmes)
    {
        var eq = new EquivalenceAncienne { Programmes = [.. programmes.Distinct(StringComparer.Ordinal)] };
        var bib = BaseDb2.Bibliotheque(config);
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync();

        // Requête 1 : toutes les lignes PRT000P1 des programmes demandés
        await using (var cmd = cnx.CreateCommand())
        {
            cmd.CommandText = $"SELECT APGM, AUSR, AGROUP, AOPT01, AOPT02, AOPT03, AOPT04, AOPT05, AOPT06, AOPT07, AOPT08 FROM {bib}.PRT000P1 " +
                              $"WHERE APGM IN ({string.Join(", ", eq.Programmes.Select(_ => "?"))})";
            foreach (var p in eq.Programmes) cmd.Parameters.Valeur(p);
            await using var rd = await cmd.ExecuteReaderAsync();
            while (await rd.ReadAsync())
            {
                var programme = rd.Texte(0);
                var ligne = new Ligne(programme, rd.Texte(1).ToUpperInvariant(), rd.Texte(2), Enumerable.Range(3, 8).Select(i => rd.Texte(i)).ToList());
                eq._toutes.Add(ligne);
                if (ligne.Utilisateur != "") Ajouter(eq._personnelles, (programme, ligne.Utilisateur), ligne);
                else if (ligne.Groupe != "") Ajouter(eq._groupes, (programme, ligne.Groupe), ligne);
            }
        }

        // Requête 2 : le groupe de chaque profil
        await using (var cmd = cnx.CreateCommand())
        {
            cmd.CommandText = $"SELECT RPRF, AGROUP FROM {bib}.AI00F";
            await using var rd = await cmd.ExecuteReaderAsync();
            while (await rd.ReadAsync())
            {
                var profil = rd.Texte(0).ToUpperInvariant();
                if (profil == "") continue;
                if (!eq._groupesDuProfil.TryGetValue(profil, out var groupes)) eq._groupesDuProfil[profil] = groupes = [];
                groupes.Add(rd.Texte(1));
            }
        }
        return eq;
    }

    private static void Ajouter(Dictionary<(string, string), List<Ligne>> index, (string, string) cle, Ligne ligne)
    {
        if (!index.TryGetValue(cle, out var liste)) index[cle] = liste = [];
        liste.Add(ligne);
    }

    // Les profils d'AI00F
    public Task<IReadOnlyList<string>> ProfilsAsync() =>
        Task.FromResult<IReadOnlyList<string>>([.. _groupesDuProfil.Keys.Order(StringComparer.Ordinal)]);

    // Groupe du profil (vide si aucun) ; plusieurs groupes différents pour un même profil : la lecture d'origine
    // (FETCH FIRST 1 ROW ONLY sans ordre) est indéterminée, voir Ambigu
    public string Groupe(string profil) =>
        _groupesDuProfil.TryGetValue(profil, out var g) ? g.Order(StringComparer.Ordinal).FirstOrDefault() ?? "" : "";

    // Ligne retenue pour (programme, profil), selon la règle de référence ; null = aucune ligne
    public OptionsProgramme? Reference(string programme, string profil)
    {
        var ligne = LigneRetenue(programme, profil, out _);
        return ligne is null ? null : new OptionsProgramme(ligne.Options);
    }

    // Vrai si la lecture d'origine était indéterminée pour (programme, profil) : plusieurs lignes aux options différentes
    // pour la même clé, ou plusieurs groupes différents pour le profil
    public bool Ambigu(string programme, string profil)
    {
        LigneRetenue(programme, profil, out var ambigu);
        return ambigu;
    }

    private Ligne? LigneRetenue(string programme, string profil, out bool ambigu)
    {
        ambigu = false;
        if (_personnelles.TryGetValue((programme, profil), out var duProfil))
        {
            ambigu = OptionsDifferentes(duProfil);
            return duProfil[0];
        }
        if (!_groupesDuProfil.TryGetValue(profil, out var groupes)) return null;
        // Plusieurs groupes distincts pour le profil : indéterminé seulement si les réponses (ligne ou absence) diffèrent
        var reponses = groupes.Select(g => g == "" ? null : _groupes.GetValueOrDefault((programme, g))).ToList();
        ambigu = reponses.Select(l => l is null ? "-" : string.Join("|", l.Select(x => string.Join("|", x.Options)))).Distinct().Count() > 1
                 || reponses.Any(l => l is not null && OptionsDifferentes(l));
        var groupe = Groupe(profil);
        return groupe != "" && _groupes.TryGetValue((programme, groupe), out var duGroupe) ? duGroupe[0] : null;
    }

    private static bool OptionsDifferentes(List<Ligne> lignes) =>
        lignes.Select(l => string.Join("|", l.Options)).Distinct().Count() > 1;

    // Interdit = option du rang donné (1 à 8) à « ** » dans la ligne retenue
    private bool Interdit(string programme, string profil, int rang) =>
        Reference(programme, profil) is { } o && o.Options.Count >= rang && o.Options[rang - 1].Trim() == "**";

    // Réponse attendue du droit pour le profil, selon la traduction (règle écrite ici, indépendamment du code testé)
    public bool Permis(Droit droit, string profil) => droit.Ancien switch
    {
        TraductionAncienne.Option o => !Interdit(o.Programme, profil, o.Rang),
        TraductionAncienne.OptionEtTotal ot => !Interdit(ot.Programme, profil, 1) && !Interdit(ot.Programme, profil, ot.Rang),
        TraductionAncienne.AucunTotal a => a.Programmes.All(p => !Interdit(p, profil, 1)),
        TraductionAncienne.LigneExigee l => Reference(l.Programme, profil) is not null && !Interdit(l.Programme, profil, 1),
        TraductionAncienne.ToujoursPermis => true,
        _ => throw new NotSupportedException($"Traduction non couverte par la référence : {droit.Ancien.GetType().Name}."),
    };

    // Vrai si un des programmes lus par le droit est ambigu pour le profil
    public bool Ambigu(Droit droit, string profil) => ProgrammesDuDroit(droit).Any(p => Ambigu(p, profil));

    public static IEnumerable<string> ProgrammesDuDroit(Droit droit) => droit.Ancien switch
    {
        TraductionAncienne.Option o => [o.Programme],
        TraductionAncienne.OptionEtTotal ot => [ot.Programme],
        TraductionAncienne.AucunTotal a => a.Programmes,
        TraductionAncienne.LigneExigee l => [l.Programme],
        _ => [],
    };

    // Ligne personnelle (AUSR = profil) existante pour le programme
    public bool ALignePersonnelle(string programme, string profil) => _personnelles.ContainsKey((programme, profil));

    // Ligne de groupe (AUSR à blanc, AGROUP = groupe du profil) existante pour le programme
    public bool ALigneDeGroupe(string programme, string profil) =>
        Groupe(profil) is { Length: > 0 } g && _groupes.ContainsKey((programme, g));

    // Comptage demandé : lignes PRT000P1 avec AUSR et AGROUP renseignés, par programme
    public IReadOnlyDictionary<string, int> LignesPersonnelleEtGroupe() =>
        _toutes.Where(l => l.Utilisateur != "" && l.Groupe != "").GroupBy(l => l.Programme).ToDictionary(g => g.Key, g => g.Count());

    // Profils sans ligne personnelle pour l'un des programmes dont le groupe porte une ligne où AUSR est renseigné (AUSR et
    // AGROUP tous deux remplis) : l'ancienne lecture des commandes, par AGROUP seul, pouvait retenir cette ligne d'un autre profil
    public IReadOnlyList<string> ProfilsExposesALAncienneLecture(params string[] programmes) =>
    [
        .. _groupesDuProfil.Keys.Order(StringComparer.Ordinal).Where(profil => Groupe(profil) != "" && programmes.Any(p =>
            !_personnelles.ContainsKey((p, profil))
            && _toutes.Any(l => l.Programme == p && l.Utilisateur != "" && l.Groupe == Groupe(profil)))),
    ];
}

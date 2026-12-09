using Microsoft.Extensions.Configuration;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Droits;

namespace NetPrint.Tests.Droits;

// Outil de preuve d'équivalence entre le service de droits (position « Ancien ») et les anciennes tables PRT000P1, AI00F et
// B000F, réutilisé par les tests de chaque module converti.
// Fichier partagé : il est dans NetPrint.Noyau.Tests et lié (<Compile Include=... Link=...>) dans les projets de tests des modules,
// qui ne peuvent pas se référencer entre eux. Il ne dépend que de IConfiguration (jamais de BaseDeTest, propre à chaque projet).
// Lecture seule : des requêtes SELECT sur PRT000P1, AI00F et B000F, rien n'est écrit.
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
        TraductionAncienne.SeulementNouveau => false,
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

    // Résultat d'une comparaison de tous les profils d'AI00F sur des droits : écarts « profil, droit, attendu, obtenu »,
    // comparaisons exclues (lecture d'origine indéterminée), et par droit le nombre de profils refusés et permis (comparés)
    public sealed record Comparaison(IReadOnlyList<string> Profils, int Compares, List<string> Ecarts, List<string> Ignores,
        IReadOnlyDictionary<string, (int Refuses, int Permis)> ParDroit);

    // obtenu(profil, droit) : réponse du code testé
    public async Task<Comparaison> ComparerAsync(IReadOnlyList<Droit> droits, Func<string, Droit, Task<bool>> obtenu)
    {
        var profils = await ProfilsAsync();
        var ecarts = new List<string>();
        var ignores = new List<string>();
        var parDroit = droits.ToDictionary(d => d.Code, _ => (Refuses: 0, Permis: 0));
        int compares = 0;
        foreach (var profil in profils)
            foreach (var droit in droits)
            {
                if (Ambigu(droit, profil)) { ignores.Add($"{profil}/{droit.Code}"); continue; }
                var attendu = Permis(droit, profil);
                var reponse = await obtenu(profil, droit);
                compares++;
                var c = parDroit[droit.Code];
                parDroit[droit.Code] = attendu ? (c.Refuses, c.Permis + 1) : (c.Refuses + 1, c.Permis);
                if (attendu != reponse) ecarts.Add($"{profil}, {droit.Code}, attendu {attendu}, obtenu {reponse}");
            }
        return new(profils, compares, ecarts, ignores, parDroit);
    }

    // Couverture à écrire dans la sortie des tests : lignes PRT000P1 par programme, puis profils refusés et permis par droit
    public IEnumerable<string> Couverture(IReadOnlyList<Droit> droits, Comparaison c)
    {
        foreach (var programme in droits.SelectMany(ProgrammesDuDroit).Distinct())
        {
            var (perso, groupe) = Lignes(programme);
            var avecLigne = c.Profils.Count(p => Reference(programme, p) is not null);
            yield return $"  {programme} : {perso} ligne(s) personnelle(s), {groupe} ligne(s) de groupe ; {avecLigne} profil(s) sur "
                         + $"{c.Profils.Count} ont une ligne retenue (les autres : réponse « pas de ligne »)";
        }
        foreach (var droit in droits)
        {
            var (refuses, permis) = c.ParDroit[droit.Code];
            var detail = "";
            if (droit.Ancien is TraductionAncienne.OptionEtTotal ot)
            {
                // Refus venu du Total ou de l'option elle-même : seul le second prouve le rang sur la base
                var refusesProfils = c.Profils.Where(p => !Ambigu(droit, p) && !Permis(droit, p)).ToList();
                var parTotal = refusesProfils.Count(p => Interdit(ot.Programme, p, 1));
                detail = $" (dont {parTotal} par le Total, {refusesProfils.Count - parTotal} par l'option {ot.Rang} seule)";
            }
            yield return $"  {droit.Code} [{Decrire(droit)}] : {refuses} profil(s) refusé(s){detail}, {permis} permis";
        }
    }

    // ---------- Portée (B000F) ----------

    // Lecture directe de B000F, SQL recopié de l'ancienne lecture (TiersDb2) : en une fois, pour toutes les sociétés.
    // (société, profil) -> lignes (ILIMIT = 'O', RREPR)
    public static async Task<Dictionary<(int, string), List<(bool Limite, int Representant)>>> LireB000FAsync(IConfiguration config)
    {
        var lignes = new Dictionary<(int, string), List<(bool, int)>>();
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync();
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"SELECT RSOC, IPROF, RREPR, ILIMIT FROM {BaseDb2.Bibliotheque(config)}.B000F WHERE ITAG <> '*'";
        await using var rd = await cmd.ExecuteReaderAsync();
        while (await rd.ReadAsync())
        {
            var profil = rd.Texte(1).ToUpperInvariant();
            if (profil == "") continue;
            var cle = (rd.Entier(0), profil);
            if (!lignes.TryGetValue(cle, out var liste)) lignes[cle] = liste = [];
            liste.Add((rd.Texte(3) == "O", rd.Entier(2)));
        }
        return lignes;
    }

    // Résultat d'une comparaison de portée. Indetermines : (société, profil) à plusieurs lignes B000F aux réponses différentes
    // (lecture d'origine FETCH FIRST sans ordre), dont la portée obtenue doit être l'une des candidates (Divergents les décrit).
    public sealed record ComparaisonPortee(List<string> Ecarts, int Compares, int Limites, int Absents, int NonLimites,
        List<string> Indetermines, int LimitesDivergents, List<string> Divergents);

    // Réponse attendue d'une ligne B000F, écrite ici sans réutiliser PorteeAncienneDb2 : ILIMIT = 'O' => limité à RREPR, sinon tout
    private static Portee PorteeAttendue((bool Limite, int Representant) ligne) =>
        ligne.Limite ? new Portee(true, ligne.Representant) : Portee.Tout;

    // obtenu(société, profil) : portée rendue par le code testé
    public static async Task<ComparaisonPortee> ComparerPorteeAsync(Dictionary<(int, string), List<(bool Limite, int Representant)>> b000f,
        IEnumerable<int> societes, IReadOnlyList<string> profils, Func<int, string, Task<Portee>> obtenu)
    {
        var ecarts = new List<string>();
        var indetermines = new List<string>();
        var divergents = new List<string>();
        int compares = 0, limites = 0, absents = 0, nonLimites = 0, limitesDivergents = 0;
        foreach (var societe in societes)
            foreach (var profil in profils)
            {
                var reponse = await obtenu(societe, profil);
                compares++;
                if (!b000f.TryGetValue((societe, profil), out var lignes))
                {
                    absents++;
                    if (reponse != Portee.Tout) ecarts.Add($"société {societe}, profil {profil}, attendu {Portee.Tout}, obtenu {reponse}");
                    continue;
                }
                var candidats = lignes.Select(PorteeAttendue).Distinct().ToList();
                if (candidats.Count > 1)
                {
                    indetermines.Add($"{societe}/{profil}");
                    if (reponse.Limitee) limitesDivergents++;
                    divergents.Add($"{societe}/{profil} : candidats {string.Join(" ou ", candidats)}, obtenu {reponse}");
                    if (!candidats.Contains(reponse)) ecarts.Add($"société {societe}, profil {profil}, attendu l'un de {string.Join(" ou ", candidats)}, obtenu {reponse}");
                    continue;
                }
                if (candidats[0].Limitee) limites++; else nonLimites++;
                if (candidats[0] != reponse) ecarts.Add($"société {societe}, profil {profil}, attendu {candidats[0]}, obtenu {reponse}");
            }
        return new(ecarts, compares, limites, absents, nonLimites, indetermines, limitesDivergents, divergents);
    }

    // Forme écrite d'une traduction, pour comparer un catalogue à une table écrite à la main : « OptionEtTotal(DEV100, 2) »,
    // « AucunTotal(DEV100, PCCONSDEVI) », « ToujoursPermis »… suivie de « + portée » si le droit est sensible à la portée
    public static string Decrire(Droit droit) => (droit.Ancien switch
    {
        TraductionAncienne.Option o => $"Option({o.Programme}, {o.Rang})",
        TraductionAncienne.OptionEtTotal ot => $"OptionEtTotal({ot.Programme}, {ot.Rang})",
        TraductionAncienne.AucunTotal a => $"AucunTotal({string.Join(", ", a.Programmes)})",
        TraductionAncienne.LigneExigee l => $"LigneExigee({l.Programme})",
        TraductionAncienne.ToujoursPermis => "ToujoursPermis",
        TraductionAncienne.SeulementNouveau => "SeulementNouveau",
        var autre => autre.GetType().Name,
    }) + (droit.SensiblePortee ? " + portée" : "");

    // Compare un catalogue à une table écrite à la main (code -> forme écrite par Decrire), dans les deux sens
    public static IReadOnlyList<string> EcartsDeTraduction(IReadOnlyDictionary<string, string> attendu, IEnumerable<Droit> catalogue)
    {
        var droits = catalogue.ToList();
        var ecarts = new List<string>();
        foreach (var droit in droits)
        {
            if (!attendu.TryGetValue(droit.Code, out var a)) ecarts.Add($"{droit.Code} : absent de la table écrite à la main");
            else if (Decrire(droit) != a) ecarts.Add($"{droit.Code} : {Decrire(droit)}, attendu {a}");
        }
        foreach (var code in attendu.Keys.Where(c => droits.All(d => d.Code != c))) ecarts.Add($"{code} : dans la table mais pas dans le catalogue");
        return ecarts;
    }

    // Ligne personnelle (AUSR = profil) existante pour le programme
    public bool ALignePersonnelle(string programme, string profil) => _personnelles.ContainsKey((programme, profil));

    // Ligne de groupe (AUSR à blanc, AGROUP = groupe du profil) existante pour le programme
    public bool ALigneDeGroupe(string programme, string profil) =>
        Groupe(profil) is { Length: > 0 } g && _groupes.ContainsKey((programme, g));

    // Couverture : lignes PRT000P1 du programme, personnelles (AUSR renseigné) et de groupe (AUSR à blanc, AGROUP renseigné)
    public (int Personnelles, int DeGroupe) Lignes(string programme) =>
        (_toutes.Count(l => l.Programme == programme && l.Utilisateur != ""),
         _toutes.Count(l => l.Programme == programme && l.Utilisateur == "" && l.Groupe != ""));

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

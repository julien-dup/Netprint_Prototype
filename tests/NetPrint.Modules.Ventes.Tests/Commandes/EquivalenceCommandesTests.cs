using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;
using NetPrint.Tests.Droits;
using NSubstitute;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.Commandes;

// Preuve, sur NP11F (lecture seule), que les droits des commandes rendent la même réponse que les anciennes tables :
// PRT000P1 (+ AI00F pour le groupe) et B000F (représentant imposé). Les réponses de référence sont calculées en mémoire par
// EquivalenceAncienne, sans réutiliser le code testé. Un écart est un défaut de la traduction, pas du test.
// La table de traduction (droit -> programme et rang) est écrite à la main dans La_traduction_des_droits_des_commandes_est_celle_
// d_aujourd_hui : la référence lit droit.Ancien comme le code testé, sans ce test la preuve serait circulaire sur elle.
// Ce que la base prouve : les droits d'accès (DOSMEN, DOS500, PCTABBORDE) lus par ligne du profil ou ligne de son groupe, et la
// portée : profil absent de B000F ou non limité ; profil limité seulement à travers les (société, profil) à plusieurs lignes
// B000F divergentes, dont la portée obtenue doit être l'une des réponses candidates (au 08/12/2026 : deux portées limitées
// obtenues). NP11F n'a ni ligne DOS500C ni ligne DOS901. Prouvés seulement sans base : rangs d'option de DOS500C et refus par
// défaut de DOS901 (SourceDroitsAncienneTests), traduction d'une ligne B000F (PorteeAncienneDb2Tests). La préséance de la ligne
// du profil sur celle de son groupe est prouvée sur NP11F par DroitsProgrammesDb2Tests, sur d'autres programmes (DEV100…).
public class EquivalenceCommandesTests(ITestOutputHelper sortie)
{
    private static readonly int[] SocietesPortee = [1, 8, 25];
    private static readonly string[] ProgrammesComptes = ["DOS500C", "DOS901", "DOS500", "DOSMEN", "PCTABBORDE"];

    // Programmes lus par les droits des commandes, plus ceux dont on compte les lignes : même liste pour tous les tests
    private static string[] ProgrammesALire() =>
        Droits.SelectMany(EquivalenceAncienne.ProgrammesDuDroit).Concat(ProgrammesComptes).Distinct().ToArray();

    private static IReadOnlyList<Droit> Droits => DroitsCommandesCatalogue.Commandes.Concat(DroitsCommandesCatalogue.Edi).ToList();

    private static SourceDroitsAncienne Source()
    {
        var env = Substitute.For<IHostEnvironment>();
        env.EnvironmentName.Returns("Production");
        return new SourceDroitsAncienne(new DroitsProgrammesDb2(BaseDeTest.Configuration, env), new PorteeAncienneDb2(BaseDeTest.Configuration));
    }

    private sealed record ResultatDroits(EquivalenceAncienne Eq, IReadOnlyList<string> Profils, List<string> Ecarts, List<string> Ignores, int Compares, double Secondes,
        IReadOnlyList<string> Exposes);

    private async Task<ResultatDroits> ComparerDroitsAsync()
    {
        var eq = await EquivalenceAncienne.ChargerAsync(BaseDeTest.Configuration, ProgrammesALire());
        var profils = await eq.ProfilsAsync();
        var source = Source();

        // Comptages à rapporter (pas des échecs)
        sortie.WriteLine("Lignes PRT000P1 avec AUSR et AGROUP renseignés : " + string.Join(", ",
            ProgrammesComptes.Select(p => $"{p} = {eq.LignesPersonnelleEtGroupe().GetValueOrDefault(p)}")));
        var exposes = eq.ProfilsExposesALAncienneLecture("DOS500C", "DOS901");
        sortie.WriteLine($"Profils sans ligne personnelle dont le groupe porte une ligne avec AUSR renseigné (DOS500C ou DOS901) : {exposes.Count}"
                         + (exposes.Count < 30 ? " : " + string.Join(", ", exposes) : ""));

        // Tous les profils d'AI00F ; les comparaisons indéterminées (plusieurs lignes aux réponses différentes) sont exclues et listées
        var ecarts = new List<string>();
        var ignores = new List<string>();
        int compares = 0;
        var chrono = Stopwatch.StartNew();
        foreach (var profil in profils)
        {
            var utilisateur = new UtilisateurConnecte(profil, 8, "Société 8", 0);
            foreach (var droit in Droits)
            {
                if (eq.Ambigu(droit, profil)) { ignores.Add($"{profil}/{droit.Code}"); continue; }
                var attendu = eq.Permis(droit, profil);
                var obtenu = await source.PeutAsync(utilisateur, droit, default);
                compares++;
                if (attendu != obtenu) ecarts.Add($"{profil}, {droit.Code}, attendu {attendu}, obtenu {obtenu}");
            }
        }
        sortie.WriteLine($"Profils d'AI00F comparés : {profils.Count} (x {Droits.Count} droits = {compares} comparaisons) en {chrono.Elapsed.TotalSeconds:F0} s");
        if (ignores.Count > 0) sortie.WriteLine($"Comparaisons exclues (lecture d'origine indéterminée, {ignores.Count}) : {string.Join(", ", ignores)}");
        return new(eq, profils, ecarts, ignores, compares, chrono.Elapsed.TotalSeconds, exposes);
    }

    // Table écrite à la main, d'après les options lues par le code d'avant la conversion (DOS500S, PRTMEN, DOS901, tableau de bord EDI)
    [Fact]
    public void La_traduction_des_droits_des_commandes_est_celle_d_aujourd_hui()
    {
        var attendu = new Dictionary<string, (string[] Programmes, int Rang, bool AucunTotal, bool LigneExigee)>
        {
            ["commandes.acceder"] = (["DOS500", "DOSMEN"], 0, true, false),
            ["commandes.creer"] = (["DOS500C"], 2, false, false),
            ["commandes.solder"] = (["DOS500C"], 2, false, false),
            ["commandes.modifier"] = (["DOS500C"], 3, false, false),
            ["commandes.supprimer"] = (["DOS500C"], 4, false, false),
            ["commandes.editer"] = (["DOS500C"], 7, false, false),
            ["commandes.forcer-encours"] = (["DOS901"], 0, false, true),
            ["edi.acceder"] = (["PCTABBORDE"], 0, true, false),
        };
        var ecarts = new List<string>();
        foreach (var droit in Droits)
        {
            if (!attendu.TryGetValue(droit.Code, out var a)) { ecarts.Add($"{droit.Code} : absent de la table écrite à la main"); continue; }
            switch (droit.Ancien)
            {
                case TraductionAncienne.AucunTotal t when a.AucunTotal:
                    if (!t.Programmes.SequenceEqual(a.Programmes)) ecarts.Add($"{droit.Code} : programmes {string.Join("+", t.Programmes)}, attendu {string.Join("+", a.Programmes)}");
                    break;
                case TraductionAncienne.LigneExigee l when a.LigneExigee:
                    if (l.Programme != a.Programmes[0]) ecarts.Add($"{droit.Code} : programme {l.Programme}, attendu {a.Programmes[0]}");
                    break;
                case TraductionAncienne.Option o when !a.AucunTotal && !a.LigneExigee:
                    if (o.Programme != a.Programmes[0] || o.Rang != a.Rang) ecarts.Add($"{droit.Code} : {o.Programme} rang {o.Rang}, attendu {a.Programmes[0]} rang {a.Rang}");
                    break;
                default:
                    ecarts.Add($"{droit.Code} : forme de traduction {droit.Ancien.GetType().Name} inattendue");
                    break;
            }
        }
        foreach (var code in attendu.Keys.Where(c => Droits.All(d => d.Code != c))) ecarts.Add($"{code} : dans la table mais plus dans le catalogue");
        Assert.True(ecarts.Count == 0, "Traduction différente de celle d'aujourd'hui :\n" + string.Join("\n", ecarts));
    }

    [FactDb2]
    public async Task Les_droits_des_commandes_repondent_comme_PRT000P1()
    {
        var r = await ComparerDroitsAsync();
        Assert.True(r.Compares > 0, "Aucune comparaison de droit : la preuve serait vide.");
        Assert.True(r.Ignores.Count < r.Compares, $"Trop d'exclusions ({r.Ignores.Count}) pour {r.Compares} comparaisons.");
        Assert.True(r.Ecarts.Count == 0, $"{r.Ecarts.Count} écart(s) (profil, droit, attendu, obtenu) :\n" + string.Join("\n", r.Ecarts));
        // Seul changement de comportement connu : la ligne de groupe se lit à AUSR blanc (avant : par AGROUP seul, ligne d'un
        // collègue possible). La référence porte la règle corrigée : ces profils ne seraient donc pas vus comme des écarts.
        Assert.True(r.Exposes.Count == 0,
            "La règle de groupe corrigée change la réponse de ces profils (ligne PRT000P1 DOS500C ou DOS901 à AUSR et AGROUP remplis "
            + "dans leur groupe, sans ligne personnelle) : élargissement possible (DOS500C) ou perte du forçage (DOS901). "
            + "Ne pas retirer ce contrôle : voir docs/guide-technique/fondations/droits.md (règle de lecture d'une ligne PRT000P1) "
            + "et le dire à David avant la livraison. " + string.Join(", ", r.Exposes));
    }

    // Cas exigés des données : une réponse venue d'une ligne personnelle et une venue d'une ligne de groupe (tous programmes des
    // droits des commandes). Les autres cas absents sont constatés dans la sortie, sans échec.
    [FactDb2]
    public async Task Les_donnees_couvrent_les_cas_des_droits_des_commandes()
    {
        var eq = await EquivalenceAncienne.ChargerAsync(BaseDeTest.Configuration, ProgrammesALire());
        var profils = await eq.ProfilsAsync();
        var programmes = Droits.SelectMany(EquivalenceAncienne.ProgrammesDuDroit).Distinct().ToList();
        var duProfil = profils.Any(p => programmes.Any(g => eq.ALignePersonnelle(g, p)));
        var duGroupe = profils.Any(p => programmes.Any(g => !eq.ALignePersonnelle(g, p) && eq.ALigneDeGroupe(g, p)));

        const string Couvert = "rangs d'option et refus par défaut prouvés sans base par SourceDroitsAncienneTests";
        if (!profils.Any(p => eq.ALignePersonnelle("DOS500C", p) && eq.ALigneDeGroupe("DOS500C", p)))
            sortie.WriteLine("Ligne personnelle + ligne de groupe sur DOS500C : absent des données de NP11F ; préséance contrôlée, tous "
                             + "programmes confondus, par DroitsProgrammesDb2Tests (voir sa sortie), pas sans base.");
        if (!profils.Any(p => eq.Reference("DOS500C", p) is not null))
            sortie.WriteLine($"Ligne DOS500C : absent des données de NP11F, {Couvert}.");
        if (!profils.Any(p => eq.Reference("DOS901", p) is not null))
            sortie.WriteLine($"Ligne DOS901 : absent des données de NP11F, {Couvert}.");

        var manques = new List<string>();
        if (!duProfil) manques.Add("profil dont la réponse vient d'une ligne personnelle");
        if (!duGroupe) manques.Add("profil dont la réponse vient d'une ligne de groupe");
        Assert.True(manques.Count == 0, "Cas absents des données de NP11F : " + string.Join(" ; ", manques));
    }

    // Lecture directe de B000F, SQL recopié de l'ancienne lecture (TiersDb2) : en une fois, pour toutes les sociétés
    private static async Task<Dictionary<(int, string), List<(bool Limite, int Representant)>>> LireB000FAsync()
    {
        var config = BaseDeTest.Configuration;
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

    // Indetermines : (société, profil) à plusieurs lignes B000F aux réponses différentes (lecture d'origine FETCH FIRST sans ordre) :
    // la portée obtenue doit être l'une des réponses candidates. LimitesDivergents : ceux-là dont la portée obtenue est limitée.
    private sealed record ResultatPortee(List<string> Ecarts, int Compares, int Limites, int Absents, int NonLimites, List<string> Indetermines,
        int LimitesDivergents);

    // Réponse attendue d'une ligne B000F, écrite ici sans réutiliser PorteeAncienneDb2 : ILIMIT = 'O' => limité à RREPR, sinon tout
    private static Portee Attendue((bool Limite, int Representant) ligne) =>
        ligne.Limite ? new Portee(true, ligne.Representant) : Portee.Tout;

    private async Task<ResultatPortee> ComparerPorteeAsync()
    {
        var config = BaseDeTest.Configuration;
        var eq = await EquivalenceAncienne.ChargerAsync(config, "DOS500C");
        var b000f = await LireB000FAsync();
        var profils = (await eq.ProfilsAsync()).Concat(b000f.Keys.Select(k => k.Item2)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var source = Source();
        var droit = DroitsCommandesCatalogue.Commandes.Single(d => d.Code == DroitsCommandesCatalogue.Acceder);
        Assert.True(droit.SensiblePortee);

        var ecarts = new List<string>();
        var indetermines = new List<string>();
        var divergents = new List<string>();
        int compares = 0, limites = 0, absents = 0, nonLimites = 0, limitesDivergents = 0;
        var chrono = Stopwatch.StartNew();
        foreach (var societe in SocietesPortee)
            foreach (var profil in profils)
            {
                var obtenu = await source.PorteeAsync(new UtilisateurConnecte(profil, societe, "Société " + societe, 0), droit, default);
                compares++;
                if (!b000f.TryGetValue((societe, profil), out var lignes))
                {
                    absents++;
                    if (obtenu != Portee.Tout) ecarts.Add($"société {societe}, profil {profil}, attendu {Portee.Tout}, obtenu {obtenu}");
                    continue;
                }
                var candidats = lignes.Select(Attendue).Distinct().ToList();
                if (candidats.Count > 1)
                {
                    // Lecture d'origine indéterminée : la portée obtenue doit être l'une des réponses possibles
                    indetermines.Add($"{societe}/{profil}");
                    if (obtenu.Limitee) limitesDivergents++;
                    divergents.Add($"{societe}/{profil} : candidats {string.Join(" ou ", candidats)}, obtenu {obtenu}");
                    if (!candidats.Contains(obtenu)) ecarts.Add($"société {societe}, profil {profil}, attendu l'un de {string.Join(" ou ", candidats)}, obtenu {obtenu}");
                    continue;
                }
                if (candidats[0].Limitee) limites++; else nonLimites++;
                if (candidats[0] != obtenu) ecarts.Add($"société {societe}, profil {profil}, attendu {candidats[0]}, obtenu {obtenu}");
            }
        sortie.WriteLine($"Portée : {profils.Count} profils x {SocietesPortee.Length} sociétés, {compares} comparés ({limites} limités à ligne unique, "
                         + $"{absents} absents de B000F, {indetermines.Count} à lignes divergentes) en {chrono.Elapsed.TotalSeconds:F0} s");
        if (divergents.Count > 0)
            sortie.WriteLine($"Lignes B000F aux réponses différentes (portée obtenue contrôlée parmi les candidats), {divergents.Count} :\n  "
                             + string.Join("\n  ", divergents));
        return new(ecarts, compares, limites, absents, nonLimites, indetermines, limitesDivergents);
    }

    [FactDb2]
    public async Task La_portee_des_commandes_repond_comme_B000F()
    {
        var r = await ComparerPorteeAsync();
        Assert.True(r.Compares > 0, "Aucune comparaison de portée : la preuve serait vide.");
        Assert.True(r.Indetermines.Count < r.Compares, $"Trop de lignes divergentes ({r.Indetermines.Count}) pour {r.Compares} comparaisons.");
        Assert.True(r.Ecarts.Count == 0, $"{r.Ecarts.Count} écart(s) :\n" + string.Join("\n", r.Ecarts));
    }

    // Cas exigés : un profil absent de B000F et un profil présent non limité. L'absence de profil limité est constatée dans la
    // sortie, sans échec : la traduction d'une ligne limitée n'est alors prouvée que sans base (PorteeAncienneDb2Tests).
    [FactDb2]
    public async Task Les_donnees_couvrent_les_cas_de_portee_des_commandes()
    {
        var r = await ComparerPorteeAsync();
        if (r.Limites == 0 && r.LimitesDivergents == 0)
            sortie.WriteLine("Profil limité (ILIMIT = 'O') : aucune portée limitée obtenue sur les données de NP11F ; lecture d'une ligne "
                             + "limitée prouvée seulement sans base (PorteeAncienneDb2Tests).");
        else if (r.Limites == 0)
            sortie.WriteLine($"Profil limité : seulement parmi les lignes divergentes ({r.LimitesDivergents} portée(s) limitée(s) obtenue(s) "
                             + "et contrôlée(s) parmi les candidats), aucun profil limité à ligne unique.");
        var manques = new List<string>();
        if (r.Absents == 0) manques.Add("profil absent de B000F");
        if (r.NonLimites == 0) manques.Add("profil présent dans B000F et non limité");
        Assert.True(manques.Count == 0, "Cas absents des données de NP11F : " + string.Join(" ; ", manques));
    }
}

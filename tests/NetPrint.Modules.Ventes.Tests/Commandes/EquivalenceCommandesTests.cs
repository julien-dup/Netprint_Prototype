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
// Ce que la base prouve : la règle de lecture des lignes (ligne du profil, sinon ligne de son groupe, sinon aucune), les droits
// d'accès (DOSMEN, DOS500, PCTABBORDE) et la portée non limitée (profil absent de B000F ou non limité). Ce qu'elle ne prouve pas
// (NP11F n'a ni ligne DOS500C ni ligne DOS901, ni profil limité exploitable) n'est prouvé que par les tests sans base :
// rangs d'option de DOS500C, refus par défaut de DOS901, profil limité (SourceDroitsAncienneTests).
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

    private sealed record ResultatDroits(EquivalenceAncienne Eq, IReadOnlyList<string> Profils, List<string> Ecarts, List<string> Ignores, int Compares, double Secondes);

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
        return new(eq, profils, ecarts, ignores, compares, chrono.Elapsed.TotalSeconds);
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
    }

    // Cas exigés des données : une réponse venue d'une ligne personnelle et une venue d'une ligne de groupe (tous programmes des
    // droits des commandes). Les autres cas absents sont constatés dans la sortie, sans échec : couverts par SourceDroitsAncienneTests.
    [FactDb2]
    public async Task Les_donnees_couvrent_les_cas_des_droits_des_commandes()
    {
        var eq = await EquivalenceAncienne.ChargerAsync(BaseDeTest.Configuration, ProgrammesALire());
        var profils = await eq.ProfilsAsync();
        var programmes = Droits.SelectMany(EquivalenceAncienne.ProgrammesDuDroit).Distinct().ToList();
        var duProfil = profils.Any(p => programmes.Any(g => eq.ALignePersonnelle(g, p)));
        var duGroupe = profils.Any(p => programmes.Any(g => !eq.ALignePersonnelle(g, p) && eq.ALigneDeGroupe(g, p)));

        const string Couvert = "couvert par SourceDroitsAncienneTests";
        if (!profils.Any(p => eq.ALignePersonnelle("DOS500C", p) && eq.ALigneDeGroupe("DOS500C", p)))
            sortie.WriteLine($"Ligne personnelle + ligne de groupe sur DOS500C : non couvert par les données de NP11F, {Couvert}.");
        if (!profils.Any(p => eq.Reference("DOS500C", p) is not null))
            sortie.WriteLine($"Ligne DOS500C : non couvert par les données de NP11F, {Couvert}.");
        if (!profils.Any(p => eq.Reference("DOS901", p) is not null))
            sortie.WriteLine($"Ligne DOS901 : non couvert par les données de NP11F, {Couvert}.");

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

    private sealed record ResultatPortee(List<string> Ecarts, int Compares, int Limites, int Absents, int NonLimites, List<string> Indetermines);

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
        int compares = 0, limites = 0, absents = 0, nonLimites = 0;
        var chrono = Stopwatch.StartNew();
        foreach (var societe in SocietesPortee)
            foreach (var profil in profils)
            {
                Portee attendu;
                if (!b000f.TryGetValue((societe, profil), out var lignes)) { attendu = Portee.Tout; absents++; }
                else if (lignes.Distinct().Count() > 1) { indetermines.Add($"{societe}/{profil}"); continue; }
                else
                {
                    attendu = lignes[0].Limite ? new Portee(true, lignes[0].Representant) : Portee.Tout;
                    if (lignes[0].Limite) limites++; else nonLimites++;
                }
                var obtenu = await source.PorteeAsync(new UtilisateurConnecte(profil, societe, "Société " + societe, 0), droit, default);
                compares++;
                if (attendu != obtenu) ecarts.Add($"société {societe}, profil {profil}, attendu {attendu}, obtenu {obtenu}");
            }
        sortie.WriteLine($"Portée : {profils.Count} profils x {SocietesPortee.Length} sociétés, {compares} comparés ({limites} limités, {absents} absents de B000F) en {chrono.Elapsed.TotalSeconds:F0} s");
        if (indetermines.Count > 0)
            sortie.WriteLine($"Exclus : plusieurs lignes B000F aux réponses différentes (lecture d'origine indéterminée), {indetermines.Count} : {string.Join(", ", indetermines)}");
        return new(ecarts, compares, limites, absents, nonLimites, indetermines);
    }

    [FactDb2]
    public async Task La_portee_des_commandes_repond_comme_B000F()
    {
        var r = await ComparerPorteeAsync();
        Assert.True(r.Compares > 0, "Aucune comparaison de portée : la preuve serait vide.");
        Assert.True(r.Indetermines.Count < r.Compares, $"Trop d'exclusions ({r.Indetermines.Count}) pour {r.Compares} comparaisons.");
        Assert.True(r.Ecarts.Count == 0, $"{r.Ecarts.Count} écart(s) :\n" + string.Join("\n", r.Ecarts));
    }

    // Cas exigés : un profil absent de B000F et un profil présent non limité. L'absence de profil limité exploitable est constatée
    // dans la sortie, sans échec : le profil limité est couvert par SourceDroitsAncienneTests.
    [FactDb2]
    public async Task Les_donnees_couvrent_les_cas_de_portee_des_commandes()
    {
        var r = await ComparerPorteeAsync();
        if (r.Limites == 0)
            sortie.WriteLine("Profil limité (ILIMIT = 'O') exploitable : non couvert par les données de NP11F, couvert par SourceDroitsAncienneTests. "
                             + $"Cas exclus (lignes B000F aux réponses divergentes) : {string.Join(", ", r.Indetermines)}.");
        var manques = new List<string>();
        if (r.Absents == 0) manques.Add("profil absent de B000F");
        if (r.NonLimites == 0) manques.Add("profil présent dans B000F et non limité");
        Assert.True(manques.Count == 0, "Cas absents des données de NP11F : " + string.Join(" ; ", manques));
    }
}

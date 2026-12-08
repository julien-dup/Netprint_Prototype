using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;
using NetPrint.Tests.Droits;
using NSubstitute;
using Xunit.Abstractions;

namespace NetPrint.Noyau.Tests.Droits;

// Preuve, sur NP11F (lecture seule), que les droits déclarés par le Noyau (DroitsNoyau : articles, consultation des tiers,
// administration des connexions Microsoft) rendent la même réponse que les anciennes tables : PRT000P1 (+ AI00F pour le groupe)
// et B000F (représentant imposé des tiers). Réponses de référence calculées en mémoire par EquivalenceAncienne, sans réutiliser
// le code testé ; table de traduction écrite à la main (sans elle la preuve serait circulaire). Un écart est un défaut de la
// traduction, pas du test. Les droits de Ventes : EquivalenceVentesTests (tests de Ventes).
public class EquivalenceNoyauTests(ITestOutputHelper sortie)
{
    private static readonly int[] SocietesPortee = [1, 8, 25];

    private static IReadOnlyList<Droit> Droits => DroitsNoyau.Tous;

    private static SourceDroitsAncienne Source()
    {
        var env = Substitute.For<IHostEnvironment>();
        env.EnvironmentName.Returns("Production");
        return new SourceDroitsAncienne(new DroitsProgrammesDb2(BaseDeTest.Configuration, env), new PorteeAncienneDb2(BaseDeTest.Configuration));
    }

    // Table écrite à la main, d'après le code d'avant la conversion (ArticlesDb2 sur SPF010, TiersDb2 sur B000F sans programme
    // PRT000P1, administration des connexions sur une ligne PRTENTRA exigée)
    [Fact]
    public void La_traduction_des_droits_du_Noyau_est_celle_d_aujourd_hui()
    {
        var attendu = new Dictionary<string, string>
        {
            ["administration.connexions"] = "LigneExigee(PRTENTRA)",
            ["administration.utilisateurs"] = "LigneExigee(PRTENTRA)",   // faute de droit d'administrateur dans l'ancien système
            ["articles.modifier"] = "OptionEtTotal(SPF010, 3)",
            ["articles.cloturer"] = "OptionEtTotal(SPF010, 4)",
            ["tiers.consulter"] = "ToujoursPermis + portée",
        };

        var ecarts = EquivalenceAncienne.EcartsDeTraduction(attendu, Droits);

        Assert.True(ecarts.Count == 0, "Traduction différente de celle d'aujourd'hui :\n" + string.Join("\n", ecarts));
    }

    [FactDb2]
    public async Task Les_droits_du_Noyau_repondent_comme_PRT000P1()
    {
        var programmes = Droits.SelectMany(EquivalenceAncienne.ProgrammesDuDroit).Distinct().ToArray();
        var eq = await EquivalenceAncienne.ChargerAsync(BaseDeTest.Configuration, programmes);
        var source = Source();
        var chrono = Stopwatch.StartNew();

        var r = await eq.ComparerAsync(Droits, (profil, droit) => source.PeutAsync(new UtilisateurConnecte(profil, 8, "Société 8", 0), droit, default));

        sortie.WriteLine($"Profils d'AI00F comparés : {r.Profils.Count} (x {Droits.Count} droits = {r.Compares} comparaisons) en {chrono.Elapsed.TotalSeconds:F0} s");
        if (r.Ignores.Count > 0) sortie.WriteLine($"Comparaisons exclues (lecture d'origine indéterminée, {r.Ignores.Count}) : {string.Join(", ", r.Ignores)}");
        sortie.WriteLine("Couverture sur NP11F :");
        foreach (var ligne in eq.Couverture(Droits, r)) sortie.WriteLine(ligne);
        var exposes = eq.ProfilsExposesALAncienneLecture(programmes);
        sortie.WriteLine($"Profils exposés à la règle de groupe corrigée, sur ces programmes : {exposes.Count}"
                         + (exposes.Count > 0 ? " : " + string.Join(", ", exposes) : ""));

        Assert.True(r.Compares > 0, "Aucune comparaison de droit : la preuve serait vide.");
        Assert.True(r.Ignores.Count < r.Compares, $"Trop d'exclusions ({r.Ignores.Count}) pour {r.Compares} comparaisons.");
        Assert.True(r.Ecarts.Count == 0, $"{r.Ecarts.Count} écart(s) (profil, droit, attendu, obtenu) :\n" + string.Join("\n", r.Ecarts));
    }

    // Portée de la consultation des tiers (tiers.consulter, représentant imposé), même méthode que pour les commandes et les
    // devis : B000F lu en une fois ; lignes divergentes pour un (société, profil) => la portée obtenue est l'une des candidates.
    [FactDb2]
    public async Task La_portee_des_tiers_repond_comme_B000F()
    {
        var config = BaseDeTest.Configuration;
        var eq = await EquivalenceAncienne.ChargerAsync(config, "SPF010");
        var b000f = await EquivalenceAncienne.LireB000FAsync(config);
        var profils = (await eq.ProfilsAsync()).Concat(b000f.Keys.Select(k => k.Item2)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var droit = DroitsNoyau.Tous.Single(d => d.Code == DroitsNoyau.ConsulterTiers);
        Assert.True(droit.SensiblePortee, "tiers.consulter doit être sensible à la portée : sinon la portée vaut Tout sans rien lire.");
        var source = Source();
        var chrono = Stopwatch.StartNew();

        var r = await EquivalenceAncienne.ComparerPorteeAsync(b000f, SocietesPortee, profils,
            (societe, profil) => source.PorteeAsync(new UtilisateurConnecte(profil, societe, "Société " + societe, 0), droit, default));

        sortie.WriteLine($"Portée de tiers.consulter : {profils.Count} profils x {SocietesPortee.Length} sociétés, {r.Compares} comparés "
                         + $"({r.Limites} limités à ligne unique, {r.NonLimites} non limités, {r.Absents} absents de B000F, "
                         + $"{r.Indetermines.Count} à lignes divergentes dont {r.LimitesDivergents} portée(s) limitée(s) obtenue(s)) "
                         + $"en {chrono.Elapsed.TotalSeconds:F0} s");
        if (r.Divergents.Count > 0)
            sortie.WriteLine("Lignes B000F aux réponses différentes (portée obtenue contrôlée parmi les candidats) :\n  " + string.Join("\n  ", r.Divergents));
        if (r.Limites == 0) sortie.WriteLine("Aucun profil limité à ligne B000F unique : lecture d'une ligne limitée prouvée sans base (PorteeAncienneDb2Tests).");

        Assert.True(r.Compares > 0, "Aucune comparaison de portée : la preuve serait vide.");
        Assert.True(r.Absents > 0 && r.NonLimites > 0, $"Cas absents des données : {r.Absents} profil(s) absent(s) de B000F, {r.NonLimites} non limité(s).");
        Assert.True(r.Indetermines.Count < r.Compares, $"Trop de lignes divergentes ({r.Indetermines.Count}) pour {r.Compares} comparaisons.");
        Assert.True(r.Ecarts.Count == 0, $"{r.Ecarts.Count} écart(s) :\n" + string.Join("\n", r.Ecarts));
    }
}

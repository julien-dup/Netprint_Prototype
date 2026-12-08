using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Modules;
using NetPrint.Socle.Session;
using NetPrint.Tests.Droits;
using NSubstitute;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.Droits;

// Preuve, sur NP11F (lecture seule), que les droits des devis, des documents, des produits et des accès aux modules de Ventes
// (Disponibilité, Proformas, Clients, Articles) rendent la même réponse que les anciennes tables : PRT000P1 (+ AI00F pour le
// groupe) et B000F (représentant imposé des devis). Les réponses de référence sont calculées en mémoire par EquivalenceAncienne,
// sans réutiliser le code testé. Un écart est un défaut de la traduction, pas du test.
// La table de traduction est écrite à la main (La_traduction_des_droits_est_celle_d_aujourd_hui), d'après l'inventaire du code
// d'avant la conversion : la référence lit droit.Ancien comme le code testé, sans cette table la preuve serait circulaire.
// Les droits du Noyau (articles.modifier, articles.cloturer, tiers.consulter…) : EquivalenceNoyauTests (tests du Noyau).
// Ce que la base prouve dépend des lignes présentes sur NP11F : la sortie des tests l'écrit (lignes par programme, profils
// refusés et permis par droit). Un droit ToujoursPermis, ou un programme sans ligne, ne prouve que « pas de ligne = permis ».
public class EquivalenceVentesTests(ITestOutputHelper sortie)
{
    private static readonly int[] SocietesPortee = [1, 8, 25];

    // Tous les droits déclarés par les modules de AddModuleVentes() (Ventes, commandes, EDI) : un droit ajouté au catalogue
    // sans ligne dans la table écrite à la main fait échouer La_traduction_des_droits_est_celle_d_aujourd_hui
    private static IReadOnlyList<Droit> Droits { get; } =
        [.. new ServiceCollection().AddModuleVentes().Where(d => d.ServiceType == typeof(DescriptionModule))
            .Select(d => d.ImplementationInstance).OfType<DescriptionModule>().SelectMany(m => m.DroitsDeclares)];

    private static string[] ProgrammesALire() => Droits.SelectMany(EquivalenceAncienne.ProgrammesDuDroit).Distinct().ToArray();

    private static SourceDroitsAncienne Source()
    {
        var env = Substitute.For<IHostEnvironment>();
        env.EnvironmentName.Returns("Production");
        return new SourceDroitsAncienne(new DroitsProgrammesDb2(BaseDeTest.Configuration, env), new PorteeAncienneDb2(BaseDeTest.Configuration));
    }

    // Table écrite à la main, d'après les options lues par le code d'avant la conversion (DroitsDevis sur DEV100 et
    // PCCONSDEVI, PCDOCUMENT, ProduitsDb2 sur MOD500, menus PCNAVIG, PCPROFORMA, PCCONSART ; Clients sans programme)
    [Fact]
    public void La_traduction_des_droits_est_celle_d_aujourd_hui()
    {
        var attendu = new Dictionary<string, string>
        {
            ["devis.acceder"] = "AucunTotal(DEV100, PCCONSDEVI) + portée",
            ["devis.creer"] = "OptionEtTotal(DEV100, 2)",
            ["devis.modifier"] = "OptionEtTotal(DEV100, 3)",
            ["devis.detail"] = "OptionEtTotal(DEV100, 5)",
            ["devis.editer"] = "OptionEtTotal(DEV100, 7)",
            ["documents.supprimer"] = "Option(PCDOCUMENT, 1)",
            ["produits.acceder"] = "AucunTotal(MOD500)",
            ["produits.modifier"] = "OptionEtTotal(MOD500, 3)",
            ["produits.cloturer"] = "OptionEtTotal(MOD500, 4)",
            ["disponibilite.acceder"] = "AucunTotal(PCNAVIG)",
            ["proformas.acceder"] = "AucunTotal(PCPROFORMA)",
            ["clients.acceder"] = "ToujoursPermis",
            ["articles.acceder"] = "AucunTotal(PCCONSART)",
            // Commandes et EDI (recopiés de EquivalenceCommandesTests)
            ["commandes.acceder"] = "AucunTotal(DOS500, DOSMEN) + portée",
            ["commandes.creer"] = "Option(DOS500C, 2)",
            ["commandes.solder"] = "Option(DOS500C, 2)",
            ["commandes.modifier"] = "Option(DOS500C, 3)",
            ["commandes.supprimer"] = "Option(DOS500C, 4)",
            ["commandes.editer"] = "Option(DOS500C, 7)",
            ["commandes.forcer-encours"] = "LigneExigee(DOS901)",
            ["edi.acceder"] = "AucunTotal(PCTABBORDE)",
        };

        var ecarts = EquivalenceAncienne.EcartsDeTraduction(attendu, Droits);

        Assert.True(ecarts.Count == 0, "Traduction différente de celle d'aujourd'hui :\n" + string.Join("\n", ecarts));
    }

    [FactDb2]
    public async Task Les_droits_repondent_comme_PRT000P1()
    {
        var eq = await EquivalenceAncienne.ChargerAsync(BaseDeTest.Configuration, ProgrammesALire());
        var source = Source();
        var chrono = Stopwatch.StartNew();

        var r = await eq.ComparerAsync(Droits, (profil, droit) => source.PeutAsync(new UtilisateurConnecte(profil, 8, "Société 8", 0), droit, default));

        sortie.WriteLine($"Profils d'AI00F comparés : {r.Profils.Count} (x {Droits.Count} droits = {r.Compares} comparaisons) en {chrono.Elapsed.TotalSeconds:F0} s");
        if (r.Ignores.Count > 0) sortie.WriteLine($"Comparaisons exclues (lecture d'origine indéterminée, {r.Ignores.Count}) : {string.Join(", ", r.Ignores)}");
        sortie.WriteLine("Couverture sur NP11F :");
        foreach (var ligne in eq.Couverture(Droits, r)) sortie.WriteLine(ligne);
        var exposes = eq.ProfilsExposesALAncienneLecture(ProgrammesALire());
        sortie.WriteLine($"Profils exposés à la règle de groupe corrigée (ligne à AUSR et AGROUP remplis dans leur groupe, sans ligne "
                         + $"personnelle), sur ces programmes : {exposes.Count}" + (exposes.Count > 0 ? " : " + string.Join(", ", exposes) : ""));
        CouvertureDev100(eq, r);

        Assert.True(r.Compares > 0, "Aucune comparaison de droit : la preuve serait vide.");
        Assert.True(r.Ignores.Count < r.Compares, $"Trop d'exclusions ({r.Ignores.Count}) pour {r.Compares} comparaisons.");
        Assert.True(r.Ecarts.Count == 0, $"{r.Ecarts.Count} écart(s) (profil, droit, attendu, obtenu) :\n" + string.Join("\n", r.Ecarts));
    }

    // Cas attendu des données : un profil refusé et un permis sur un même droit OptionEtTotal("DEV100", …). Absent : écrit, sans échec.
    private void CouvertureDev100(EquivalenceAncienne eq, EquivalenceAncienne.Comparaison r)
    {
        var dev100 = Droits.Where(d => d.Ancien is TraductionAncienne.OptionEtTotal { Programme: "DEV100" }).ToList();
        var couverts = dev100.Where(d => r.ParDroit[d.Code] is { Refuses: > 0, Permis: > 0 }).Select(d => d.Code).ToList();
        if (couverts.Count == 0)
        {
            sortie.WriteLine("DEV100 : aucun droit OptionEtTotal n'a à la fois un profil refusé et un profil permis sur NP11F ; "
                             + "rangs d'option et refus par le Total prouvés seulement sans base (SourceDroitsAncienneTests).");
            return;
        }
        var refuses = r.Profils.Where(p => dev100.Any(d => !eq.Ambigu(d, p) && !eq.Permis(d, p))).ToList();
        var parLignePersonnelle = refuses.Count(p => eq.ALignePersonnelle("DEV100", p));
        sortie.WriteLine($"DEV100 : refus et permis tous deux présents pour {string.Join(", ", couverts)} ; profils refusés sur au moins un "
                         + $"droit DEV100 : {refuses.Count} ({parLignePersonnelle} par ligne personnelle, {refuses.Count - parLignePersonnelle} par "
                         + $"ligne de groupe) : {string.Join(", ", refuses)}");
    }

    // Portée des devis (devis.acceder, représentant imposé) : même méthode que pour les commandes. Référence = B000F lu en une
    // fois ; plusieurs lignes aux réponses différentes pour un (société, profil) => la portée obtenue doit être l'une des candidates.
    [FactDb2]
    public async Task La_portee_des_devis_repond_comme_B000F()
    {
        var config = BaseDeTest.Configuration;
        var eq = await EquivalenceAncienne.ChargerAsync(config, "DEV100");
        var b000f = await EquivalenceAncienne.LireB000FAsync(config);
        var profils = (await eq.ProfilsAsync()).Concat(b000f.Keys.Select(k => k.Item2)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var droit = DroitsDevisCatalogue.Tous.Single(d => d.Code == DroitsDevisCatalogue.Acceder);
        Assert.True(droit.SensiblePortee, "devis.acceder doit être sensible à la portée : sinon la portée vaut Tout sans rien lire.");
        var source = Source();
        var chrono = Stopwatch.StartNew();

        var r = await EquivalenceAncienne.ComparerPorteeAsync(b000f, SocietesPortee, profils,
            (societe, profil) => source.PorteeAsync(new UtilisateurConnecte(profil, societe, "Société " + societe, 0), droit, default));

        sortie.WriteLine($"Portée de devis.acceder : {profils.Count} profils x {SocietesPortee.Length} sociétés, {r.Compares} comparés "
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

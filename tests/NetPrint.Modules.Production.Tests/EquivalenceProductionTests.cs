using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Modules;
using NetPrint.Socle.Session;
using NetPrint.Tests.Droits;
using Xunit.Abstractions;

namespace NetPrint.Modules.Production.Tests;

// Preuve, sur NP11F (lecture seule), que les droits de la Production rendent la même réponse que les anciennes tables :
// PRT000P1 (+ AI00F pour le groupe) (le représentant imposé se lit par ITiers, droit du Noyau, prouvé avec lui). Les réponses de référence sont calculées en mémoire par
// EquivalenceAncienne, sans réutiliser le code testé. Un écart est un défaut de la traduction, pas du test.
// La table de traduction écrite à la main est dans DroitsProductionCatalogueTests (sans elle la preuve serait circulaire).
// Ce que la base prouve dépend des lignes présentes sur NP11F : la sortie des tests l'écrit (lignes par programme, profils
// refusés et permis par droit). Un programme sans ligne ne prouve que « pas de ligne = permis ».
public class EquivalenceProductionTests(ITestOutputHelper sortie)
{


    private static IReadOnlyList<Droit> Droits { get; } =
        [.. new ServiceCollection().AddModuleProduction().Where(d => d.ServiceType == typeof(DescriptionModule))
            .Select(d => d.ImplementationInstance).OfType<DescriptionModule>().SelectMany(m => m.DroitsDeclares)];

    private static string[] ProgrammesALire() => Droits.SelectMany(EquivalenceAncienne.ProgrammesDuDroit).Distinct().ToArray();

    [FactDb2]
    public async Task Les_droits_de_la_production_repondent_comme_PRT000P1()
    {
        var eq = await EquivalenceAncienne.ChargerAsync(BaseDeTest.Configuration, ProgrammesALire());
        var source = DroitsSimules.SourceBase();
        var chrono = Stopwatch.StartNew();

        var r = await eq.ComparerAsync(Droits, (profil, droit) => source.PeutAsync(new UtilisateurConnecte(profil, 8, "Société 8", 0), droit, default));

        sortie.WriteLine($"Profils d'AI00F comparés : {r.Profils.Count} (x {Droits.Count} droits = {r.Compares} comparaisons) en {chrono.Elapsed.TotalSeconds:F0} s");
        if (r.Ignores.Count > 0) sortie.WriteLine($"Comparaisons exclues (lecture d'origine indéterminée, {r.Ignores.Count}) : {string.Join(", ", r.Ignores)}");
        sortie.WriteLine("Couverture sur NP11F :");
        foreach (var ligne in eq.Couverture(Droits, r)) sortie.WriteLine(ligne);
        var exposes = eq.ProfilsExposesALAncienneLecture(ProgrammesALire());

        Assert.True(r.Compares > 0, "Aucune comparaison de droit : la preuve serait vide.");
        Assert.True(r.Ignores.Count < r.Compares, $"Trop d'exclusions ({r.Ignores.Count}) pour {r.Compares} comparaisons.");
        Assert.True(r.Ecarts.Count == 0, $"{r.Ecarts.Count} écart(s) (profil, droit, attendu, obtenu) :\n" + string.Join("\n", r.Ecarts));
        // Règle de groupe standard (ligne du groupe à AUSR blanc) : un profil exposé changerait de réponse. Ne pas retirer ce
        // contrôle : le dire à David (docs/guide-technique/fondations/droits.md, § 3).
        Assert.True(exposes.Count == 0, "Profils exposés à la règle de groupe (ligne à AUSR et AGROUP remplis dans leur groupe, sans ligne "
                                        + "personnelle) : " + string.Join(", ", exposes));
    }
}

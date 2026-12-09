using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Logistique.Contrats;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Modules;
using NetPrint.Socle.Session;
using NetPrint.Tests.Droits;
using Xunit.Abstractions;

namespace NetPrint.Modules.Logistique.Tests;

// Preuve, sur NP11F (lecture seule), que les droits de la Logistique rendent la même réponse que les anciennes tables :
// PRT000P1 (+ AI00F pour le groupe) et B000F (représentant imposé). Les réponses de référence sont calculées en mémoire par
// EquivalenceAncienne, sans réutiliser le code testé. Un écart est un défaut de la traduction, pas du test.
// La table de traduction écrite à la main est dans DroitsLogistiqueCatalogueTests (sans elle la preuve serait circulaire).
// Ce que la base prouve dépend des lignes présentes sur NP11F : la sortie des tests l'écrit (lignes par programme, profils
// refusés et permis par droit). Un programme sans ligne ne prouve que « pas de ligne = permis ».
public class EquivalenceLogistiqueTests(ITestOutputHelper sortie)
{
    private static readonly int[] SocietesPortee = [1, 8, 25];

    private static IReadOnlyList<Droit> Droits { get; } =
        [.. new ServiceCollection().AddModuleLogistique().Where(d => d.ServiceType == typeof(DescriptionModule))
            .Select(d => d.ImplementationInstance).OfType<DescriptionModule>().SelectMany(m => m.DroitsDeclares)];

    private static string[] ProgrammesALire() => Droits.SelectMany(EquivalenceAncienne.ProgrammesDuDroit).Distinct().ToArray();

    [FactDb2]
    public async Task Les_droits_de_la_logistique_repondent_comme_PRT000P1()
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

    // Représentant imposé de la logistique (portée de bl.acceder, livraisons.acceder et opr.acceder : même lecture). Référence = B000F lu en une fois ; plusieurs lignes aux
    // réponses différentes pour un (société, profil) => la portée obtenue doit être l'une des candidates.
    [FactDb2]
    public Task La_portee_des_BL_repond_comme_B000F() => PorteeAsync(DroitsLogistiqueCatalogue.AccederBl);

    [FactDb2]
    public Task La_portee_des_livraisons_repond_comme_B000F() => PorteeAsync(DroitsLogistiqueCatalogue.AccederLivraisons);

    [FactDb2]
    public Task La_portee_des_OPR_et_des_pre_BL_repond_comme_B000F() => PorteeAsync(DroitsLogistiqueCatalogue.AccederOpr);

    private async Task PorteeAsync(string code)
    {
        var config = BaseDeTest.Configuration;
        var eq = await EquivalenceAncienne.ChargerAsync(config, "PCCONSBL");
        var b000f = await EquivalenceAncienne.LireB000FAsync(config);
        var profils = (await eq.ProfilsAsync()).Concat(b000f.Keys.Select(k => k.Item2)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var droit = Droits.Single(d => d.Code == code);
        Assert.True(droit.SensiblePortee, $"{code} doit être sensible à la portée : sinon la portée vaut Tout sans rien lire.");
        var source = DroitsSimules.SourceBase();

        var r = await EquivalenceAncienne.ComparerPorteeAsync(b000f, SocietesPortee, profils,
            (societe, profil) => source.PorteeAsync(new UtilisateurConnecte(profil, societe, "Société " + societe, 0), droit, default));

        sortie.WriteLine($"Portée de {code} : {profils.Count} profils x {SocietesPortee.Length} sociétés, {r.Compares} comparés "
                         + $"({r.Limites} limités à ligne unique, {r.NonLimites} non limités, {r.Absents} absents de B000F, "
                         + $"{r.Indetermines.Count} à lignes divergentes dont {r.LimitesDivergents} portée(s) limitée(s) obtenue(s))");
        if (r.Divergents.Count > 0)
            sortie.WriteLine("Lignes B000F aux réponses différentes (portée obtenue contrôlée parmi les candidats) :\n  " + string.Join("\n  ", r.Divergents));
        if (r.Limites == 0) sortie.WriteLine("Aucun profil limité à ligne B000F unique : lecture d'une ligne limitée prouvée sans base (PorteeAncienneDb2Tests).");

        Assert.True(r.Compares > 0, "Aucune comparaison de portée : la preuve serait vide.");
        Assert.True(r.Absents > 0 && r.NonLimites > 0, $"Cas absents des données : {r.Absents} profil(s) absent(s) de B000F, {r.NonLimites} non limité(s).");
        Assert.True(r.Indetermines.Count < r.Compares, $"Trop de lignes divergentes ({r.Indetermines.Count}) pour {r.Compares} comparaisons.");
        Assert.True(r.Ecarts.Count == 0, $"{r.Ecarts.Count} écart(s) :\n" + string.Join("\n", r.Ecarts));
    }
}

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Modules;
using NetPrint.Socle.Session;

namespace NetPrint.Tests.Droits;

// IDroits des tests d'un module converti : le vrai service du Noyau (catalogue des droits déclarés par le module et traduction
// vers l'ancien système) sur des options PRT000P1 et une portée B000F simulées. Un code de droit non déclaré, un mauvais rang
// d'option ou une portée oubliée font donc échouer les tests comme ils échoueraient dans l'application.
// Fichier partagé, comme EquivalenceAncienne : il est dans NetPrint.Noyau.Tests et lié (<Compile Include=... Link=...>) dans les
// projets de tests des modules, qui ne peuvent pas se référencer entre eux. Chaque projet en dérive son DroitsSimules (catalogue
// de son module, utilisateur par défaut, sa base de test) et son DroitsRefuses.
//   - Options : les 8 options PRT000P1 lues pour tout programme ; null = aucune ligne ;
//   - OptionsParProgramme : options propres à un programme (priment sur Options pour lui) ; un programme absent du dictionnaire
//     prend Options ;
//   - RepresentantImpose : profil limité (B000F.ILIMIT = 'O') à ce représentant ; null = pas de restriction ;
//   - ProgrammesLus : une entrée par lecture réelle de PRT000P1 ; LecturesPortee : nombre de lectures réelles de la portée.
internal abstract class DroitsSimulesCommuns(CatalogueDroits catalogue, IUtilisateurCourant courant) : IDroits
{
    public IReadOnlyList<string>? Options { get; init; }
    public IReadOnlyDictionary<string, IReadOnlyList<string>?>? OptionsParProgramme { get; init; }
    public int? RepresentantImpose { get; init; }
    public List<string> ProgrammesLus { get; } = [];
    public int LecturesPortee { get; private set; }

    private IDroits Service => new ServiceDroits(courant, catalogue, new SourceDroitsAncienne(new Programmes(this), new PorteeSimulee(this)));

    public Task<bool> PeutAsync(string droit, CancellationToken ct = default) => Service.PeutAsync(droit, ct);
    public Task ExigerAsync(string droit, string? message = null, CancellationToken ct = default) => Service.ExigerAsync(droit, message, ct);
    public Task<Portee> PorteeAsync(string droit, CancellationToken ct = default) => Service.PorteeAsync(droit, ct);
    public Task<IReadOnlySet<string>> DroitsAsync(IEnumerable<string> droits, CancellationToken ct = default) => Service.DroitsAsync(droits, ct);

    // Catalogue construit depuis les déclarations réelles d'un module (un droit manquant ou en double y échoue)
    protected static CatalogueDroits CatalogueDe(IServiceCollection services) =>
        new(services.Where(d => d.ServiceType == typeof(DescriptionModule)).Select(d => d.ImplementationInstance).OfType<DescriptionModule>());

    // Même service sur une base de test (PRT000P1 et B000F de NP11F), pour les tests d'intégration
    protected static IDroits SurBase(IUtilisateurCourant courant, CatalogueDroits catalogue, IConfiguration config) =>
        new ServiceDroits(courant, catalogue, SourceSurBase(config));

    // Source des droits sur une base de test, pour les preuves d'équivalence (profil par profil, sans session)
    protected static SourceDroitsAncienne SourceSurBase(IConfiguration config) =>
        new(new DroitsProgrammesDb2(config, new EnvironnementProduction()), new PorteeAncienneDb2(config));

    private sealed class EnvironnementProduction : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "NetPrint.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class Programmes(DroitsSimulesCommuns droits) : IDroitsProgrammes
    {
        public async Task<OptionsProgramme> LireAsync(string programme, string profil, CancellationToken ct = default) =>
            await LireExplicitesAsync(programme, profil, ct) ?? OptionsProgramme.Aucune;

        public Task<OptionsProgramme?> LireExplicitesAsync(string programme, string profil, CancellationToken ct = default)
        {
            droits.ProgrammesLus.Add(programme);
            var options = droits.OptionsParProgramme is { } parProgramme && parProgramme.TryGetValue(programme, out var propres)
                ? propres : droits.Options;
            return Task.FromResult(options is { } o ? new OptionsProgramme(o) : null);
        }
    }

    // Ancienne lecture : profil limité => son représentant (0 si RREPR vide) ; sinon tout
    private sealed class PorteeSimulee(DroitsSimulesCommuns droits) : IPorteeAncienne
    {
        public Task<Portee> LireAsync(int societe, string profil, CancellationToken ct)
        {
            droits.LecturesPortee++;
            return Task.FromResult(droits.RepresentantImpose is { } r ? new Portee(true, r) : Portee.Tout);
        }
    }
}

// IDroits substitué, pour distinguer deux droits que l'ancien système lit sur la même option.
// Tout est permis sauf les codes refusés ; le refus garde le message passé par le service.
internal abstract class DroitsRefusesCommuns(CatalogueDroits catalogue, string[] refuses) : IDroits
{
    public Task<bool> PeutAsync(string droit, CancellationToken ct = default) => Task.FromResult(Permis(droit));

    public Task ExigerAsync(string droit, string? message = null, CancellationToken ct = default) =>
        Permis(droit) ? Task.CompletedTask : throw new AccesRefuseException(message ?? $"Refusé : {droit}");

    public Task<Portee> PorteeAsync(string droit, CancellationToken ct = default) => Task.FromResult(Portee.Tout);

    public Task<IReadOnlySet<string>> DroitsAsync(IEnumerable<string> droits, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlySet<string>>(droits.Where(Permis).ToHashSet());

    private bool Permis(string droit)
    {
        catalogue.Lire(droit);   // code déclaré, sinon exception comme le vrai service
        return !refuses.Contains(droit);
    }
}

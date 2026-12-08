using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Facturation;
using NetPrint.Modules.Logistique;
using NetPrint.Modules.Production;
using NetPrint.Modules.SortiesFabrication;
using NetPrint.Modules.Ventes;
using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Modules;
using NetPrint.Socle.Session;
using NetPrint.Web.Compte;
using NetPrint.Web.Composants;

namespace NetPrint.Architecture.Tests;

// Service unique des droits : un module converti (DescriptionModule.DroitAcces renseigné) n'a plus de programme PRT000P1,
// et son accès (menu, accueil, écrans, API) passe par IDroits ; un module non converti garde le chemin par ses programmes.
public class ReglesDroits
{
    private static readonly UtilisateurConnecte Dupont = new("DUPONT", 8, "PRINTOR", 411100);

    [Fact]
    public void Un_module_converti_n_a_plus_de_programme()
    {
        var services = new ServiceCollection().AddModuleVentes().AddModuleProduction().AddModuleLogistique().AddModuleFacturation()
            .AddModuleSortiesFabrication();
        var convertis = services.Where(d => d.ServiceType == typeof(DescriptionModule))
            .Select(d => d.ImplementationInstance).OfType<DescriptionModule>().Where(m => m.DroitAcces != "").ToList();
        var fautifs = convertis.Where(m => m.Programmes.Count > 0 || !m.DroitsDeclares.Any(d => d.Code == m.DroitAcces))
            .Select(m => $"{m.Code} ({m.Nom})").ToList();
        Assert.True(fautifs.Count == 0,
            "Un module converti n'a plus de DescriptionModule.Programme et déclare son droit d'accès dans ses Droits : "
            + string.Join(", ", fautifs));
    }

    [Fact]
    public async Task ModulesAutorises_masque_un_module_dont_le_droit_d_acces_est_refuse()
    {
        var module = Converti();
        var autorises = new ModulesAutorises([module, Ancien()], new DroitsProgrammesVide(), new Courant(Dupont),
            new FauxDroits(_ => Task.FromResult(false)));
        var liste = await autorises.LireAsync();
        Assert.DoesNotContain(module, liste);
        Assert.Single(liste);   // le module non converti n'a pas de ligne PRT000P1 : affiché
    }

    [Fact]
    public async Task ModulesAutorises_garde_un_module_dont_le_droit_d_acces_est_permis()
    {
        var module = Converti();
        var autorises = new ModulesAutorises([module], new DroitsProgrammesVide(), new Courant(Dupont),
            new FauxDroits(code => Task.FromResult(code == "essai.acces")));
        Assert.Contains(module, await autorises.LireAsync());
    }

    [Fact]
    public async Task ModulesAutorises_garde_le_module_si_la_lecture_echoue()
    {
        var module = Converti();
        var autorises = new ModulesAutorises([module], new DroitsProgrammesVide(), new Courant(Dupont),
            new FauxDroits(_ => throw new InvalidOperationException("IBM i absent")));
        Assert.Contains(module, await autorises.LireAsync());
    }

    [Fact]
    public async Task Une_API_d_un_module_converti_est_refusee_en_403_sans_nom_de_programme()
    {
        var http = Requete(permis: false, out var corps);
        Assert.True(await AdressesProtegeesWeb.RefuserModuleInterditAsync(http));
        Assert.Equal(StatusCodes.Status403Forbidden, http.Response.StatusCode);
        Assert.Equal("Vous n'avez pas accès au module « Essai ».", Lire(corps));
    }

    [Fact]
    public async Task Une_API_d_un_module_converti_passe_si_le_droit_est_permis()
    {
        var http = Requete(permis: true, out var corps);
        Assert.False(await AdressesProtegeesWeb.RefuserModuleInterditAsync(http));
        Assert.Equal(StatusCodes.Status200OK, http.Response.StatusCode);
        Assert.Equal("", Lire(corps));
    }

    private static string Lire(MemoryStream corps) => System.Text.Encoding.UTF8.GetString(corps.ToArray());

    private static DefaultHttpContext Requete(bool permis, out MemoryStream corps)
    {
        var services = new ServiceCollection();
        services.AddSingleton(Converti());
        services.AddSingleton<IUtilisateurCourant>(new Courant(Dupont));
        services.AddSingleton<IDroitsProgrammes>(new DroitsProgrammesVide());
        services.AddSingleton<IDroits>(new FauxDroits(_ => Task.FromResult(permis)));
        services.AddScoped<ModulesAutorises>();
        corps = new MemoryStream();
        var identite = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Name, Dupont.Profil),
            new Claim(SessionNetPrint.ClaimSociete, Dupont.Societe.ToString()),
            new Claim(SessionNetPrint.ClaimNomSociete, Dupont.NomSociete),
        ], "Cookies");
        return new DefaultHttpContext
        {
            RequestServices = services.BuildServiceProvider().CreateScope().ServiceProvider,
            User = new ClaimsPrincipal(identite),
            Request = { Path = "/api/essai/rapport" },
            Response = { Body = corps },
        };
    }

    private static DescriptionModule Converti() =>
        new("ESSAI", "Essai", "/essai", "file-text", 1, typeof(ReglesDroits).Assembly,
            DroitAcces: "essai.acces", Droits: [new Droit("essai.acces", "Accéder au module Essai", "Essai", new TraductionAncienne.ToujoursPermis())]);

    private static DescriptionModule Ancien() =>
        new("ANCIEN", "Ancien", "/ancien", "file-text", 2, typeof(ReglesDroits).Assembly, Programme: "ZZZ000");

    private sealed class Courant(UtilisateurConnecte utilisateur) : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() => Task.FromResult(utilisateur);
    }

    private sealed class FauxDroits(Func<string, Task<bool>> peut) : IDroits
    {
        public Task<bool> PeutAsync(string droit, CancellationToken ct = default) => peut(droit);
        public Task ExigerAsync(string droit, string? message = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Portee> PorteeAsync(string droit, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlySet<string>> DroitsAsync(IEnumerable<string> droits, CancellationToken ct = default) => throw new NotSupportedException();
    }

    // Aucune ligne PRT000P1 : tout est permis
    private sealed class DroitsProgrammesVide : IDroitsProgrammes
    {
        public Task<OptionsProgramme> LireAsync(string programme, string profil, CancellationToken ct = default) =>
            Task.FromResult(new OptionsProgramme(["", "", "", "", "", "", "", ""]));
        public Task<OptionsProgramme?> LireExplicitesAsync(string programme, string profil, CancellationToken ct = default) =>
            Task.FromResult<OptionsProgramme?>(null);
    }
}

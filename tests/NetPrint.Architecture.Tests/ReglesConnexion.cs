using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;
using NetPrint.Noyau.Societes;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Session;
using NetPrint.Web.Compte;

namespace NetPrint.Architecture.Tests;

// Connexion (étude Entra ID, 04/12/2026, § 5.6 point 7 ; audit SECURITE.md M7) :
//   - en mode Entra, le formulaire profil / mot de passe du bureau est fermé ;
//   - les deux points d'entrée à mot de passe (bureau et atelier) portent la limite d'essais « connexion », et eux seuls.
public class ReglesConnexion
{
    [Theory]
    [InlineData(ModeConnexion.IbmI, true)]
    [InlineData(ModeConnexion.Mixte, true)]
    [InlineData(ModeConnexion.Entra, false)]
    public void Formulaire_du_bureau_refuse_en_mode_Entra(ModeConnexion mode, bool attendu)
        => Assert.Equal(attendu, EndpointsCompte.FormulaireAutorise(mode));

    // Mode Entra : départ immédiat vers Microsoft, sauf message d'erreur ou retour de « Se déconnecter » (le SSO rouvrirait
    // la session aussitôt) ; jamais dans les autres modes
    [Theory]
    [InlineData(ModeConnexion.Entra, null, false, true)]
    [InlineData(ModeConnexion.Entra, "", false, true)]
    [InlineData(ModeConnexion.Entra, null, true, false)]
    [InlineData(ModeConnexion.Entra, "Refus", false, false)]
    [InlineData(ModeConnexion.Mixte, null, false, false)]
    [InlineData(ModeConnexion.IbmI, null, false, false)]
    public void Depart_immediat_vers_Microsoft(ModeConnexion mode, string? erreur, bool deconnecte, bool attendu)
        => Assert.Equal(attendu, EndpointsCompte.DepartMicrosoftImmediat(mode, erreur, deconnecte));

    [Theory]
    [InlineData(null, 5)]
    [InlineData("1000", 1000)]
    [InlineData("0", 5)]
    [InlineData("-3", 5)]
    [InlineData("beaucoup", 5)]
    public void Essais_par_minute_lus_dans_la_configuration(string? valeur, int attendu)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(valeur is null ? [] : new Dictionary<string, string?> { [LimiteConnexion.CleEssais] = valeur })
            .Build();
        Assert.Equal(attendu, LimiteConnexion.LireEssais(config));
    }

    [Fact]
    public void Points_de_connexion_limites()
    {
        // Les points d'entrée sont lus sur une application minimale : les services des gestionnaires doivent seulement être
        // déclarés (sans cela le mappage les prendrait pour le corps de la requête), jamais construits
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton<IAuthentificateur>(_ => null!);
        builder.Services.AddSingleton<ControleAcces>(_ => null!);
        builder.Services.AddSingleton<ReglagesEntra>(_ => null!);
        builder.Services.AddSingleton<ConnexionEntraService>(_ => null!);
        builder.Services.AddSingleton<ISocietes>(_ => null!);
        builder.Services.AddSingleton<IDroitsSocietes>(_ => null!);
        builder.Services.AddSingleton<IComptesAtelier>(_ => null!);
        var app = builder.Build();
        app.MapEndpointsCompte();
        app.MapEndpointsAtelier();

        var limites = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName == LimiteConnexion.Strategie)
            .Select(e => $"{e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Single()} {e.RoutePattern.RawText}")
            .Order().ToArray();

        Assert.Equal(
            [$"POST {AdressesAtelier.CompteAtelier}/connexion", "POST /compte/connexion"],
            limites);
    }
}

using System.Security.Claims;
using System.Text.RegularExpressions;
using NetPrint.Modules.Atelier.Partage;
using NetPrint.Socle.Session;

namespace NetPrint.Architecture.Tests;

// Tablette d'atelier (décisions de Julien du 03/12 et du 07/12/2026 ; docs/guide-technique/fondations/atelier.md) :
//   - une session d'atelier n'a accès qu'aux adresses de la tablette (PosteAtelier.Autorise, appliquée par RestrictionAtelier) ;
//   - le client WebAssembly (coque et clients des familles) ne dépend que des Partages : ni Socle, ni Noyau, ni autre module
//     ne partent vers la tablette. Socle, familles et versions : ReglesAtelierVersions.
public partial class ReglesAtelier
{
    [Theory]
    [InlineData("/atelier/produits-finis", true)]
    [InlineData("/atelier/produits-finis/unite", true)]
    [InlineData("/atelier/produits-finis/declaration", true)]
    [InlineData("/atelier/produits-finis/reference", true)]
    [InlineData("/atelier/produits-finis/stockage", true)]
    [InlineData("/atelier/produits-finis/envoi", true)]
    [InlineData("/atelier/produits-finis/groupage", true)]
    [InlineData("/atelier/produits-finis/prebl", true)]
    [InlineData("/atelier/produits-finis/chargement", true)]
    [InlineData("/atelier/produits-finis/reception", true)]
    [InlineData("/atelier/produits-finis/transfert-depot", true)]
    [InlineData("/atelier/produits-finis/emplacement", true)]
    [InlineData("/atelier/produits-finis/unite?sscc=000123456", true)]
    [InlineData("/atelier/connexion?societe=8", true)]
    [InlineData("/api/atelier/session", true)]
    [InlineData("/api/atelier/unite?sscc=G00000012", true)]
    [InlineData("/api/atelier/declaration", true)]
    [InlineData("/api/atelier/reference?article=ART", true)]
    [InlineData("/api/atelier/emplacement?code=A01", true)]
    [InlineData("/api/atelier/etiquette", true)]
    [InlineData("/api/atelier/stock/depots", true)]
    [InlineData("/api/atelier/kimmel/reception", true)]
    [InlineData("/api/atelier/palettes/fusion", true)]
    [InlineData("/api/atelier/prebl/123456", true)]
    [InlineData("/api/atelier/prebl/chargement", true)]
    [InlineData("/api/atelier/stock/transfert-global", true)]
    [InlineData("/compte/atelier/connexion", true)]
    [InlineData("/compte/atelier/deconnexion", true)]
    [InlineData("/_framework/dotnet.js", true)]
    [InlineData("/_content/NetPrint.Web.Commun/saisie.js", true)]
    [InlineData("/app.css", true)]
    [InlineData("/favicon.svg", true)]
    [InlineData("/", false)]
    [InlineData("/ventes/devis", false)]
    [InlineData("/production/dossiers/1234/A/entete", false)]
    [InlineData("/fabrication/sorties", false)]                 // écran du PC (mode serveur)
    [InlineData("/api/ventes/devis/14119/0/1/C/pdf", false)]
    [InlineData("/api/production/dossiers/1234/A/arc/pdf", false)]
    [InlineData("/api/fabrication/sorties/session", false)]      // API des sorties de fabrication : plus pour la tablette (07/12)
    [InlineData("/api/ateliers/x", false)]                       // préfixe par segment, pas par texte
    [InlineData("/api/ventes/script.js", false)]                // une API reste une API, même avec une extension
    [InlineData("/_blazor", false)]                              // circuit Blazor Server : aucun écran du PC
    [InlineData("/_blazor/negotiate", false)]
    [InlineData("/j/AbCdEf", false)]                             // jeton d'un écran du PC
    [InlineData("/connexion", true)]                           // connexion du bureau : remplace la session de l'atelier
    [InlineData("/compte/connexion", true)]
    [InlineData("/compte/deconnexion", false)]
    [InlineData("/compte/parametres", false)]
    [InlineData("/atelierx", false)]
    public void Une_session_d_atelier_ne_voit_que_les_fonctions_de_la_tablette(string chemin, bool autorise) =>
        Assert.Equal(autorise, PosteAtelier.Autorise(chemin, AdressesAtelier.PrefixesAtelier));

    [Fact]
    public void La_session_d_atelier_est_reconnue_par_son_poste()
    {
        static ClaimsPrincipal Session(params Claim[] claims) =>
            new(new ClaimsIdentity(claims.Prepend(new Claim(ClaimTypes.Name, "OPERATEUR")), "Cookies"));
        var poste = new Claim(SessionNetPrint.ClaimPoste, PosteAtelier.Valeur);

        Assert.True(Session(poste).EstPosteAtelier());
        Assert.False(Session().EstPosteAtelier());
        // Claim présent mais identité non authentifiée : pas une session d'atelier
        Assert.False(new ClaimsPrincipal(new ClaimsIdentity(new[] { poste })).EstPosteAtelier());
    }

    [Fact]
    public void Le_client_de_l_atelier_ne_depend_que_des_partages_et_des_familles()
    {
        // Coque WebAssembly : le Partage du socle et les clients des familles
        var coque = Lire("src/Modules/NetPrint.Modules.Atelier.Client/NetPrint.Modules.Atelier.Client.csproj");
        var projets = Inclusions("ProjectReference", coque);
        Assert.True(projets.All(p => p.EndsWith(@"\NetPrint.Modules.Atelier.Partage.csproj") || (p.Contains(@"\NetPrint.Modules.Atelier.") && p.EndsWith(".Client.csproj"))),
            "La coque de la tablette ne doit référencer que le Partage du socle et les clients des familles : " + string.Join(", ", projets));
        Assert.Empty(Inclusions("FrameworkReference", coque));
        Assert.Equal(new[] { "Microsoft.AspNetCore.Components.WebAssembly" }, Inclusions("PackageReference", coque));
        // Client d'une famille : son Partage seulement (jamais la coque ni une autre famille)
        foreach (var famille in Familles)
        {
            var client = Lire($"src/Modules/NetPrint.Modules.Atelier.{famille}.Client/NetPrint.Modules.Atelier.{famille}.Client.csproj");
            var references = Inclusions("ProjectReference", client);
            Assert.True(references.All(p => p.EndsWith($@"\NetPrint.Modules.Atelier.{famille}.Partage.csproj")),
                $"Le client de la famille {famille} ne doit référencer que son Partage : " + string.Join(", ", references));
            Assert.Empty(Inclusions("FrameworkReference", client));
            Assert.Equal(new[] { "Microsoft.AspNetCore.Components.Web" }, Inclusions("PackageReference", client));
        }

        // Partages (socle et famille) : lus par la tablette, donc les seuls composants Blazor (qui tournent dans le navigateur) ;
        // le Partage d'une famille ne référence que celui du socle, le Partage du socle rien
        var partageSocle = Lire("src/Modules/NetPrint.Modules.Atelier.Partage/NetPrint.Modules.Atelier.Partage.csproj");
        Assert.Empty(Inclusions("ProjectReference", partageSocle));
        var partages = Familles.Select(f => Lire($"src/Modules/NetPrint.Modules.Atelier.{f}.Partage/NetPrint.Modules.Atelier.{f}.Partage.csproj")).ToList();
        foreach (var partage in partages)
            Assert.True(Inclusions("ProjectReference", partage).All(p => p.EndsWith(@"\NetPrint.Modules.Atelier.Partage.csproj")),
                "Le Partage d'une famille ne doit référencer que le Partage du socle : " + string.Join(", ", Inclusions("ProjectReference", partage)));
        foreach (var csproj in partages.Prepend(partageSocle))
        {
            Assert.Empty(Inclusions("FrameworkReference", csproj));
            Assert.Equal(new[] { "Microsoft.AspNetCore.Components.Web" }, Inclusions("PackageReference", csproj));
        }
    }

    // Familles de la tablette (à compléter à chaque nouvelle famille)
    private static readonly string[] Familles = ["ProduitsFinis", "StocksArticles"];

    [GeneratedRegex(@"<(?<balise>\w+)\s+Include=""(?<valeur>[^""]+)""")]
    private static partial Regex Inclusion();

    private static List<string> Inclusions(string balise, string csproj) =>
        Inclusion().Matches(csproj).Where(m => m.Groups["balise"].Value == balise).Select(m => m.Groups["valeur"].Value).ToList();

    private static string Lire(string chemin)
    {
        var racine = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(racine, "NetPrint_Prototype.slnx")))
            racine = Path.GetDirectoryName(racine) ?? throw new InvalidOperationException("Racine du dépôt introuvable.");
        return File.ReadAllText(Path.Combine(racine, chemin));
    }
}

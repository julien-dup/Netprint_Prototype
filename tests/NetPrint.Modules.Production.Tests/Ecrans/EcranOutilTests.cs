using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NSubstitute;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// Lot P3d : fenêtre de l'outil (schéma, légende, PDF) et de la forme de découpe
public sealed class EcranOutilTests : ContexteEcran
{
    private readonly IOutilsElement service = Substitute.For<IOutilsElement>();

    public EcranOutilTests() => Services.AddSingleton(service);

    private static FicheOutil Outil8206(bool pdfParametre) =>
        new(8206, "S", "R", 75, 98, 3, 2, 79, 101, 237, 202, 0.5m, "", "R6", true, "219", "", "8206.pdf", pdfParametre)
        {
            Client = "411022 81052 YQUEM", Forme1 = new FormePasse(50, 98, "R6", 0.5m), Forme2 = new FormePasse(22, 98, "R6", 0.5m), EcartFormes = 3,
        };

    private IRenderedComponent<FenetreOutil> Ouvrir(int numero, bool forme)
    {
        var ecran = Render<FenetreOutil>(p => p.Add(x => x.Numero, numero).Add(x => x.Forme, forme));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public void Schema_legende_et_formes_d_un_outil_a_passe()
    {
        service.OutilAsync(8206, Arg.Any<CancellationToken>()).Returns(Outil8206(true));
        var ecran = Ouvrir(8206, false);

        Assert.Equal(6, ecran.FindAll("svg rect.pose").Count);
        Assert.Equal("EABFGCD", string.Concat(ecran.FindAll("svg .lettre-cote").Select(t => t.TextContent)));   // G : rayon
        var legende = Texte(ecran.Find(".legende-outil"));
        Assert.Contains("202", legende);
        Assert.Contains("Laize forme 2", legende);
        Assert.Contains("411022 81052 YQUEM", ecran.Find(".entete-outil").TextContent);
        Assert.Equal("api/production/outils/8206/pdf", ecran.Find("a.bouton").GetAttribute("href"));
    }

    [Fact]
    public void Pdf_grise_sans_repertoire_parametre()
    {
        service.OutilAsync(8206, Arg.Any<CancellationToken>()).Returns(Outil8206(false));
        var ecran = Ouvrir(8206, false);

        Assert.Empty(ecran.FindAll("a.bouton"));
        Assert.Contains("non paramétré", ecran.Find(".pied-fenetre button[disabled]").GetAttribute("title"));
    }

    [Fact]
    public void Forme_de_decoupe_avec_ses_deux_pdf()
    {
        service.FormeAsync(4567, Arg.Any<CancellationToken>()).Returns(
            new FicheForme(4567, "ETUI 12", "Étui parfum", 320, 450, 8, 4, 2, "D01", "", "4567.pdf", "", true, true));
        var ecran = Ouvrir(4567, true);

        Assert.Contains("Étui parfum", ecran.Find(".corps-fenetre").TextContent);
        Assert.Single(ecran.FindAll("a.bouton"));                                  // PDF de la forme
        Assert.Contains("Aucun PDF", ecran.Find(".pied-fenetre button[disabled]").GetAttribute("title"));   // pas d'étude
    }

    [Fact]
    public void Outil_inconnu()
    {
        var ecran = Ouvrir(99, false);
        Assert.Contains("Outil inconnu", ecran.Find(".message-erreur").TextContent);
    }
}

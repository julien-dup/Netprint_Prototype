using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Noyau.Parametres;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Marges d'impression des offres (recette du 20/11) : ex-Offre.ini, maintenant paramètres de la société (domaine OFFRE)
public class MargesOffresSaasTests
{
    private sealed class Parametres : IParametresSaas
    {
        public readonly Dictionary<(string, string), string> Valeurs = new();

        public Task<string?> LireAsync(string domaine, string cle, CancellationToken ct = default) =>
            Task.FromResult(Valeurs.TryGetValue((domaine, cle), out var v) ? v : null);

        public Task EcrireAsync(string domaine, string cle, string valeur, CancellationToken ct = default)
        {
            Valeurs[(domaine, cle)] = valeur;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Ecriture_puis_lecture_en_mm_avec_point_decimal()
    {
        var p = new Parametres();
        await MargesOffresSaas.EcrireAsync(p, new MargesImpressionOffre(10, 12.5m, 45, 30), CancellationToken.None);
        Assert.Equal("12.5", p.Valeurs[("OFFRE", "MARGEDROITE")]);
        Assert.Equal("45", p.Valeurs[("OFFRE", "MARGEHAUT")]);
        Assert.Equal(new MargesImpressionOffre(10, 12.5m, 45, 30), await MargesOffresSaas.LireAsync(p, CancellationToken.None));
    }

    [Fact]
    public async Task Valeur_absente_ou_illisible_vaut_zero()
    {
        var p = new Parametres();
        p.Valeurs[("OFFRE", "MARGEHAUT")] = "abc";
        p.Valeurs[("OFFRE", "MARGEBAS")] = "7,5";
        Assert.Equal(new MargesImpressionOffre(0, 0, 0, 7.5m), await MargesOffresSaas.LireAsync(p, CancellationToken.None));
    }
}

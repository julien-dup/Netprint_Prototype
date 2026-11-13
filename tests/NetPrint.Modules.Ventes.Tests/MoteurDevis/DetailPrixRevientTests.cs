using NetPrint.Modules.Ventes.Moteur;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Recette du 13/11 : détail du prix de revient du récap (postes fixes au rang 0 à 3, puis opérations par atelier)
public sealed class DetailPrixRevientTests
{
    private static List<PosteMarge> Postes(params PosteMarge[] operations) =>
    [
        new("M   ", "Matières", 0, 10m, 1m, 0), new("P   ", "Papiers", 43.927m, 303.49m, 7.46m, 0),
        new("S   ", "Ss-traitance", 0, 0, 0, 0), new("T   ", "Transport", 0, 18.39m, 0, 0), .. operations,
    ];

    [Fact]
    public void Un_total_papier_un_total_par_atelier_puis_matieres_et_port()
    {
        var lignes = DetailPrixRevient.Lignes(Postes(
                new("1PAO", "PAO", 2, 41.37m, 0, 0), new("4HP6", "HP6600", 3, 200m, 3m, 0), new("4FIN", "Finition", 1, 25.62m, 1.06m, 0),
                new("9VID", "Vide", 0, 0, 0, 0)),
            new Dictionary<string, string> { ["1"] = "PREPRESSE", ["4"] = "IMPRESSION ROTO" }, 1, 1);

        Assert.Equal(["Papier", "1 PREPRESSE", "4 IMPRESSION ROTO", "Matières", "Port"], lignes.Select(l => l.Libelle));
        Assert.Equal("43,93 kg", lignes[0].Complement);
        Assert.Equal((225.62m, 4.06m), (lignes[2].Total, lignes[2].MillePlus));
        Assert.Equal("HP6600, Finition", lignes[2].Complement);
        Assert.Equal("01 lieu(x) en 01 fois", lignes[4].Complement);
    }

    // Un poste d'opération dont le code vaut celui d'un poste fixe (atelier « P », section à blanc) reste dans les ateliers
    [Fact]
    public void Poste_d_operation_au_code_d_un_poste_fixe_compte_dans_son_atelier()
    {
        var postes = Postes(new PosteMarge("P   ", "", 1, 12.5m, 0, 0));

        var lignes = DetailPrixRevient.Lignes(postes, new Dictionary<string, string>(), 1, 1);

        Assert.Equal(postes.Sum(p => p.PrQuantite), lignes.Sum(l => l.Total));
        Assert.Contains(lignes, l => l.Libelle == "Atelier P" && l.Total == 12.5m);
    }
}

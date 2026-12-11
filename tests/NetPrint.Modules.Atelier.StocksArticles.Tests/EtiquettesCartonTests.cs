using NetPrint.Modules.Atelier.StocksArticles.Impressions;
using NetPrint.Modules.Atelier.StocksArticles.Partage;

namespace NetPrint.Modules.Atelier.StocksArticles.Tests;

// Étiquettes des cartons (lot SA5) : blocs de l'étiquette de contenu, PDF produits
public class EtiquettesCartonTests
{
    private static UniteCarton Unite(string sscc, string article, int of, decimal quantite, int commande = 900) =>
        new(sscc, article, "", "Étui", "REF", 1, "PREPA", quantite, of, "A", commande, "B", "CDE-1", "Client");

    private static readonly FormatEtiquette Format = new("PRINTOR PACKAGING", "45305 ASCOUX", 100, 100);

    [Fact]
    public void Contenu_regroupe_par_article_lot_et_commande()
    {
        var carton = new CartonStocks(3, 0, false, 0,
            [Unite("S1", "ART1", 12345, 100), Unite("S2", "ART1", 12345, 50), Unite("S3", "ART1", 12346, 20), Unite("S4", "ART2", 12345, 10)]);
        var contenus = EtiquettesCarton.Contenus(carton);
        Assert.Equal(3, contenus.Count);
        Assert.Equal(new ContenuEtiquette("ART1", "12345A", "REF", "Étui", "CDE-1", "00900B", 150), contenus[0]);
    }

    // StocksArticles PETREL : référence propre au client si elle existe, unité de vente après la quantité
    [Fact]
    public void Contenu_avec_la_reference_client_et_l_unite_de_vente()
    {
        var carton = new CartonStocks(3, 0, false, 0,
        [
            Unite("S1", "ART1", 12345, 2.5m) with { RefClient = "CLI-9", UniteVente = "KG" },
            Unite("S2", "ART2", 12345, 10) with { UniteVente = "UN" },
        ]);
        var contenus = EtiquettesCarton.Contenus(carton, refClient: true);
        Assert.Equal(("CLI-9", "KG", 2.5m), (contenus[0].RefImprime, contenus[0].UniteVente, contenus[0].Quantite));
        Assert.Equal(("REF", "UN"), (contenus[1].RefImprime, contenus[1].UniteVente));
        Assert.Equal(("REF", ""), (EtiquettesCarton.Contenus(carton)[0].RefImprime, EtiquettesCarton.Contenus(carton)[0].UniteVente));
    }

    [Fact]
    public void Pdf_de_l_etiquette_carton()
    {
        var opr = new OprStocks(1234, "CLIENT", "", "Destinataire", "1 rue A", "", "31000", "Toulouse", "", []);
        var pdf = EtiquettesCarton.Carton(Format, opr, 7);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public void Pdf_de_l_etiquette_de_contenu_deux_blocs_par_page()
    {
        var carton = new CartonStocks(3, 0, true, 0, [Unite("S1", "ART1", 12345, 100), Unite("S2", "ART2", 12345, 5), Unite("S3", "ART3", 1, 1)]);
        var pdf = EtiquettesCarton.Contenu(Format, 1234, 3, EtiquettesCarton.Contenus(carton), new DateOnly(2026, 12, 10));
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }
}

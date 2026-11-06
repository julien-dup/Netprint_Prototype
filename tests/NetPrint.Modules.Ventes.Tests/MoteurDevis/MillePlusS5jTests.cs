using NetPrint.Modules.Ventes.Moteur;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Lot S5j : détail du pied mille plus écrit dans D5000F (mêmes données que MargesPiedS5dTests)
public class MillePlusS5jTests
{
    private static readonly TauxPiedEnregistres Taux = new(5, 0, 0, 0, 0, 0, 0.10m, 15, 0, 0, 2, 0, 0);
    private static readonly decimal[] Tfm = [10, 20, 30, 5, 8, 10, 25, 0, 0, 0];

    [Fact]
    public void Detail_mille_plus_methode_A()
    {
        var m = CalculDev100.Pied(new EntreesPied("A", 0, 0, 0, 0, 0, 0, 0, 0, 0, Tfm, Taux, 1000, 1000,
            new EntreesMillePlus(12.34m, 100, 100, 20, 30, 40, 60, 100, 50.5m))).MillePlus!;
        Assert.Equal(5.05m, m.Manutention);      // 50,5 kg × 0,10 € (DEMFMM)
        Assert.Equal(8.34m, m.Escompte);         // 2 % de 417,10 (DEMESM)
        Assert.Equal(0m, m.Ristourne);
        Assert.Equal(m.Majorations, m.Escompte + m.Ristourne + m.FraisFinanciers + m.FraisStockage + m.MajorationReglement);
    }
}

using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Règles de la consultation des devis sans base : restriction représentant (R6, défaut 1 de la revue du 09/11) et
// valeur du devis (recalculée après la décomposition, défaut 2)
public sealed class ConsultationDevisReglesTests
{
    [Fact]
    public void Avec_un_numero_un_representant_tape_ne_filtre_pas()
    {
        var c = new CriteresDevis { Numero = 14119, Representant = 12 };

        ConsultationDevisService.Restreindre(c, impose: null);

        Assert.Null(c.Representant);
    }

    [Fact]
    public void Avec_un_numero_le_representant_impose_filtre_toujours()
    {
        var c = new CriteresDevis { Numero = 14119, Representant = 12 };

        ConsultationDevisService.Restreindre(c, impose: 7);

        Assert.Equal(7, c.Representant);
    }

    // 27/11 (Julien) : profil limité : filtre saisissable, autre représentant refusé, vide = le sien
    [Fact]
    public void Representant_limite_un_autre_representant_est_refuse()
    {
        var c = new CriteresDevis { Representant = 12 };

        var ex = Assert.Throws<NetPrint.Socle.RegleMetierException>(() => ConsultationDevisService.Restreindre(c, impose: 7));

        Assert.Equal("Votre profil ne peut consulter que les devis du représentant 7.", ex.Message);
    }

    [Fact]
    public void Representant_limite_filtre_vide_ou_le_sien()
    {
        var vide = new CriteresDevis { Profil = "NP11" };
        var sien = new CriteresDevis { Representant = 7 };

        ConsultationDevisService.Restreindre(vide, impose: 7);
        ConsultationDevisService.Restreindre(sien, impose: 7);

        Assert.Equal(7, vide.Representant);
        Assert.Equal(7, sien.Representant);
    }

    [Fact]
    public void Sans_numero_le_representant_tape_filtre()
    {
        var c = new CriteresDevis { Representant = 12 };

        ConsultationDevisService.Restreindre(c, impose: null);

        Assert.Equal(12, c.Representant);
    }

    [Theory]
    [InlineData(120, 5000, 1000, 600)]            // 120 € le mille × 5 000 ex.
    [InlineData(450, 5000, 999999999, 450)]       // « le tout » : le PV remis
    [InlineData(0, 5000, 1000, null)]             // pas de PV remis
    [InlineData(120, 5000, 0, null)]              // unité inconnue
    public void Valeur_du_devis(int pvRemis, int quantite, int tnum, int? attendu) =>
        Assert.Equal((decimal?)attendu, ConsultationDevisService.Valeur(pvRemis, quantite, tnum));
}

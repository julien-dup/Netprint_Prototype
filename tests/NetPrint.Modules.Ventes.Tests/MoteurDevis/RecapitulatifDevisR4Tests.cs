using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Récapitulatif PDF du devis sans l'IBM i (DEV100P2), lot R4 : dossiers précédents, dorure.
public class RecapitulatifDevisR4Tests
{
    [Fact]
    public void Dossier_precedent_04201()
    {
        // 02/02/24, dossier 25762 O, modèle 000464A, 800 à 3,60 UN (PDF de l'AS400)
        var d = Assert.Single(RecapitulatifDevis.DossiersPrecedents(
            [new RecapDossierBrut(25762, "O", "201268 BAC 13 12 11", 464, "A", 2, 2, 2024, 800, 3.60m, "UN", 0)]));
        Assert.Equal("02/02/24", d.Date);
        Assert.Equal("25762 O", d.Dossier);
        Assert.Equal("000464A", d.Modele);
        Assert.Equal(800, d.Quantite);
    }

    [Fact]
    public void Dorure_metrage_par_rouleau()
    {
        // 120 m² en laize de 40 mm : 3 000 m, en 2 rouleaux : 1 500 m chacun
        var l = RecapitulatifDevis.Dorure(new RecapDorureBrut(1, 120, 0, 40, 2, "FILM OR", false, 0, 0));
        Assert.Equal(40, l.Laize);
        Assert.Equal(1500, l.Metrage);
    }

    [Fact]
    public void Dorure_gestion_speciale_laize_proportionnelle_a_la_largeur()
    {
        // Gestion spéciale : laize saisie × largeur de la matière / 1000 (0,5 × 0,640 = 0,32)
        var l = RecapitulatifDevis.Dorure(new RecapDorureBrut(1, 64, 0, 0.5m, 0, "FILM", true, 640, 0));
        Assert.Equal(0.32m, l.Laize);
        Assert.Equal(0, l.Metrage);           // laize en m tronquée à 3 décimales : 0,000
    }

    [Fact]
    public void Dorure_sans_laize_pas_de_metrage() =>
        Assert.Equal(0, RecapitulatifDevis.Dorure(new RecapDorureBrut(1, 120, 0, 0, 2, "FILM", false, 0, 0)).Metrage);
}

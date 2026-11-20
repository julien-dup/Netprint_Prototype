using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Services;
using static NetPrint.Modules.Ventes.Tests.Commandes.SaisieLignesServiceTests;

namespace NetPrint.Modules.Ventes.Tests.Commandes;

// Articles avec nomenclature (NEG520 l. 4727-4830, CTL520 l. 996-1027), sans base
public class NomenclatureTests
{
    private static LigneSaisie Compose() => new()
    {
        CodeVente = "2", Article = "203580", Statut = StatutsLigne.ALaDemande, Quantite = 1000, Unite = "UN", PrixBrut = 700, PrixNet = 700,
        Remise = 5, PrixSaisi = true, Montant = 700000, DateLivraison = new(2026, 12, 7), NumeroAdresse = 22, NumeroAppel = "A1",
        Commentaire1 = "Quai 2", Designation = "COFFRET", Texte = "Texte du coffret", MaxiLivrable = 1100, MaxiSaisi = true,
        TauxCommission = 3, Devis = new ReferenceDevis(1, 0, 1), AvertissementsAcceptes = ["stock"],
    };

    [Theory]
    [InlineData(false, true, false)]   // ANOPT1 blanc : composant compris dans le prix du composé, ligne gratuite
    [InlineData(true, false, true)]    // ANOPT1 = O : à facturer, prix à définir
    public void Ligne_du_composant_image_du_compose(bool aFacturer, bool gratuite, bool aDefinir)
    {
        var k = SaisieLignesService.Composant(Contexte(), Compose(), Article(), "9P1894", "", 2, aFacturer);

        Assert.Equal(("9P1894", "", "ETIQUETTE TEST", "ligne 1\nligne 2", "NF1", "LM"), (k.Article, k.Indice, k.Designation, k.Texte, k.Norme, k.Unite));
        Assert.Equal((2000, 2200, StatutsLigne.ALaDemande), (k.Quantite!.Value, k.MaxiLivrable!.Value, k.Statut));
        Assert.Equal((0m, (decimal?)null, 0m, 0m, true), (k.PrixBrut!.Value, k.Remise, k.PrixNet, k.Montant, k.PrixSaisi));
        Assert.Equal((gratuite, aDefinir), (k.Gratuite, k.PrixADefinir));
        Assert.Equal(3m, k.PrixCession);                                   // prix de revient (cession non obligatoire)
        // Repris du composé : livraison, adresse, code vente, commentaires
        Assert.Equal((new DateOnly(2026, 12, 7), 22, "2", "Quai 2"), (k.DateLivraison!.Value, k.NumeroAdresse!.Value, k.CodeVente, k.Commentaire1));
        Assert.Equal((0, 0, (ReferenceDevis?)null), (k.NumeroLigne, k.LigneComposee, k.Devis));
        Assert.Empty(k.AvertissementsAcceptes);
        Assert.Equal("9P1894|", k.ArticleComplete);
    }

    [Fact]
    public void Composant_prix_de_cession_si_la_societe_l_impose() =>
        Assert.Equal(4m, SaisieLignesService.Composant(Contexte() with { PrixCessionObligatoire = true }, Compose(), Article(), "K", "", 1, false).PrixCession);

    [Theory]
    [InlineData(5000, 1000, 3000, null)]       // 4 000 disponibles pour 3 000
    [InlineData(5000, 1000, 4000, null)]
    [InlineData(5000, 1000, 4500, 4000.0)]     // insuffisant : le disponible est rendu
    public void Disponible_d_un_composant(int entree, int reserve, int besoin, double? disponible) =>
        Assert.Equal(disponible is { } d ? (decimal)d : null, SaisieLignesService.Disponible(entree, reserve, besoin));

    [Fact]
    public void Appel_du_composant_sur_sa_ligne_a_la_demande()
    {
        var origine = Compose().Avec(x => { x.NumeroLigne = 1; x.QuantiteOrigine = 1000; });
        var origineComposant = Compose().Avec(x =>
        {
            (x.NumeroLigne, x.Article, x.LigneComposee, x.Quantite, x.QuantiteOrigine, x.PrixBrut) = (2, "9P1894", 1, 2000, 2000, 30);
        });
        var appel = new LigneSaisie
        {
            Quantite = 300, DateLivraison = new(2026, 12, 15), NumeroAppel = "APP 7", DateAppel = new(2026, 12, 1), NumeroAdresse = 5,
            Commentaire1 = "Urgent",
        };

        var l = SaisieLignesService.AppelComposant(origineComposant, appel, origine, 2);
        Assert.True(l.EstAppel);
        Assert.Equal((2, "9P1894", 600, 30m), (l.LigneOrigine, l.Article, l.Quantite!.Value, l.PrixBrut!.Value));
        Assert.Equal((new DateOnly(2026, 12, 15), "APP 7", 5, "Urgent"), (l.DateLivraison!.Value, l.NumeroAppel, l.NumeroAdresse!.Value, l.Commentaire1));
        Assert.Equal(0, l.LigneComposee);   // posé à l'écriture : n° de l'appel du composé
        // Composant retiré de la nomenclature depuis : rapport des quantités des deux contrats
        Assert.Equal(600, SaisieLignesService.AppelComposant(origineComposant, appel, origine, null).Quantite);
    }

    // Quantité du composé passée de 1000 à 1500 : composant (2 par composé) retouché à 2100 → 3100 ; maxi suivi
    [Fact]
    public void Quantite_du_composant_suit_l_ecart_du_compose()
    {
        var composant = Compose().Avec(x => { x.Quantite = 2100; x.MaxiLivrable = 2200; });
        var compose = Compose().Avec(x => { x.Quantite = 1500; x.MaxiLivrable = 1600; });
        Assert.Equal((3100, (int?)3200), SaisieLignesService.QuantiteComposant(composant, 1000, compose, 2));
        compose.MaxiLivrable = null;
        Assert.Equal((3100, (int?)2200), SaisieLignesService.QuantiteComposant(composant, 1000, compose, 2));
        // Composant sorti de la nomenclature : au prorata
        Assert.Equal((3150, (int?)2200), SaisieLignesService.QuantiteComposant(composant, 1000, compose, null));
        // Baisse au-delà de ce qui reste : négatif (refusé par le service)
        compose.Quantite = 0;
        Assert.Equal(100, SaisieLignesService.QuantiteComposant(composant, 1000, compose, 2).Quantite);
        compose.Quantite = -100;
        Assert.True(SaisieLignesService.QuantiteComposant(composant, 1000, compose, 3).Quantite < 0);
    }

    [Fact]
    public void Ligne_dupliquee_ou_appel_sans_lien_de_composant()
    {
        var composant = Compose().Avec(x => { x.NumeroLigne = 3; x.LigneComposee = 1; });
        Assert.Equal(0, SaisieLignesService.Dupliquer(composant).LigneComposee);
        Assert.Equal(0, SaisieLignesService.NouvelAppel(composant).LigneComposee);
    }
}

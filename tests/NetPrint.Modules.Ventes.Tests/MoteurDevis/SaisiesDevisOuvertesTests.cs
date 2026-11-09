using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Verrou de saisie d'un devis dans l'application : une seule saisie le détient, même pour deux onglets du même profil
public class SaisiesDevisOuvertesTests
{
    [Fact]
    public void Une_seconde_saisie_du_meme_devis_ne_prend_pas_le_verrou()
    {
        var saisies = new SaisiesDevisOuvertes();
        object onglet1 = new(), onglet2 = new();

        Assert.True(saisies.Prendre("0008C1234501", onglet1));
        Assert.False(saisies.Prendre("0008C1234501", onglet2));
        Assert.True(saisies.Prendre("0008C1234502", onglet2));   // autre hypothèse : autre verrou
    }

    [Fact]
    public void Seule_la_saisie_detentrice_rend_le_verrou()
    {
        var saisies = new SaisiesDevisOuvertes();
        object onglet1 = new(), onglet2 = new();
        saisies.Prendre("0008C1234501", onglet1);

        saisies.Rendre("0008C1234501", onglet2);   // fermeture de l'onglet qui simulait
        Assert.False(saisies.Prendre("0008C1234501", onglet2));

        saisies.Rendre("0008C1234501", onglet1);
        Assert.True(saisies.Prendre("0008C1234501", onglet2));
    }
}

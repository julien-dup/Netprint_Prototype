using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Tests.Produits;

// Modification, clôture et réactivation d'un produit : règles, puis écritures sur un produit d'essai de Clarins (411100 376),
// remis dans son état d'origine
[Collection("Produit d'essai de Clarins")]
public class ModificationProduitTests
{
    [Fact]
    public void Droits_MOD500() =>
        Assert.Equal(new DroitsProduit(true, false, true), DroitsProduit.Lire(["", "", "**", ""]));

    [Fact]
    public void Controles_de_la_saisie()
    {
        var toutes = ProduitsDb2.ZonesModifiables.Select(z => z.Colonne).ToHashSet();
        ModificationProduit Saisie() => new() { CompteGeneral = 411100, CompteClient = 376, Categorie = "02", SousCategorie = "R", Designation1 = "x" };
        ProduitsService.ControlerSaisie(Saisie(), toutes);
        var sansClient = Saisie(); sansClient.CompteClient = null;
        Assert.Equal("Le compte client doit être renseigné.", Assert.Throws<RegleMetierException>(() => ProduitsService.ControlerSaisie(sansClient, toutes)).Message);
        var sansDesignation = Saisie(); sansDesignation.Designation1 = "";
        Assert.Equal("La désignation 1 doit être renseignée.", Assert.Throws<RegleMetierException>(() => ProduitsService.ControlerSaisie(sansDesignation, toutes)).Message);
        var version = Saisie(); version.Version = 1;
        Assert.Equal("Le n° de devis doit être renseigné.", Assert.Throws<RegleMetierException>(() => ProduitsService.ControlerSaisie(version, toutes)).Message);
        var format = Saisie(); format.LargeurFini = 12.345m;
        Assert.Throws<RegleMetierException>(() => ProduitsService.ControlerSaisie(format, toutes));
        // Unité blanche d'un ancien produit : contrôlée seulement si elle est changée
        var ancienne = Saisie(); ancienne.Unite = "";
        ProduitsService.ControlerSaisie(ancienne, new HashSet<string> { "MDES2" });
    }

    [Fact]
    public void Seules_les_zones_changees_sont_ecrites()
    {
        var origine = ProduitsDb2.ZonesModifiables.ToDictionary(z => z.Colonne, z => (object?)(z.Valeur(new ModificationProduit()) is string ? "" : 0m));
        (origine["MDES1"], origine["MCAT"], origine["MDESPE"]) = ("Étiquette ", "02", 20240230m);   // date invalide en base
        var m = new ModificationProduit { Designation1 = "Étiquette", Categorie = "02", Unite = "", Origine = origine };
        Assert.Empty(ProduitsDb2.ZonesModifiees(m));
        m.Designation2 = "Nouvelle";
        Assert.Equal(["MDES2"], ProduitsDb2.ZonesModifiees(m).Select(z => z.Colonne));
        // Texte libre passé en majuscules : c'est une modification ; code en majuscules : non
        m.Designation1 = "ÉTIQUETTE";
        m.Categorie = "02";
        Assert.Contains("MDES1", ProduitsDb2.ZonesModifiees(m).Select(z => z.Colonne));
    }

    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() =>
            Task.FromResult(new UtilisateurConnecte("NP11", BaseDeTest.Societe, "TEST", BaseDeTest.CompteGeneral));
    }

    private static ProduitsService Service()
    {
        var u = new Utilisateur();
        return new(new ProduitsDb2(BaseDeTest.Configuration), new TiersService(new TiersDb2(BaseDeTest.Configuration), u), u);
    }

    // Premier produit actif de Clarins
    private static async Task<int> ProduitEssaiAsync()
    {
        var r = await Service().RechercherAsync(new CriteresProduits { CompteGeneral = BaseDeTest.CompteGeneral, CompteClient = BaseDeTest.CompteClient });
        return r.Lignes.First(p => !p.Cloture).Numero;
    }

    [FactDb2Ecriture]
    public async Task Modification_puis_conflit_entre_deux_postes()
    {
        var service = Service();
        var numero = await ProduitEssaiAsync();
        var origine = (await service.PreparerModificationAsync(numero))!;
        try
        {
            var m = (await service.PreparerModificationAsync(numero))!;
            var autrePoste = (await service.PreparerModificationAsync(numero))!;
            m.Designation2 = "Essai NetPrint " + DateTime.Now.ToString("HHmmss");
            await service.ModifierAsync(m);
            Assert.Equal(m.Designation2, (await service.LireAsync(numero))!.Designation2);

            autrePoste.Designation2 = "Autre poste";
            var conflit = await Assert.ThrowsAsync<RegleMetierException>(() => service.ModifierAsync(autrePoste));
            Assert.StartsWith("Le produit a été modifié", conflit.Message);
        }
        finally
        {
            var remise = (await service.PreparerModificationAsync(numero))!;
            remise.Designation2 = origine.Designation2;
            await service.ModifierAsync(remise);
        }
        Assert.Equal(origine.Designation2, (await service.LireAsync(numero))!.Designation2);
    }

    [FactDb2Ecriture]
    public async Task Cloture_puis_reactivation()
    {
        var service = Service();
        var numero = await ProduitEssaiAsync();
        try
        {
            await service.CloturerAsync(numero);
            Assert.True((await service.LireAsync(numero))!.Cloture);
            var ex = await Assert.ThrowsAsync<RegleMetierException>(() => service.PreparerModificationAsync(numero));
            Assert.Equal("Modification impossible, le produit est clôturé.", ex.Message);
        }
        finally
        {
            await service.ReactiverAsync(numero);
        }
        Assert.False((await service.LireAsync(numero))!.Cloture);
    }
}

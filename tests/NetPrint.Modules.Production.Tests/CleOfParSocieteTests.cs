using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Clé d'un nouvel OF réglée par société (Production:CleOf:<société>) : lettre calculée (GETCLE) par défaut ; pour les
// sociétés du serveur 192.168.8.10 (RAUCLEF, David 20/11), catégorie 01 → « 3 », 02 → « 4 », autres → clé calculée.
public sealed class CleOfParSocieteTests
{
    private static IConfiguration Config(params (string Cle, string Valeur)[] valeurs) =>
        new ConfigurationBuilder().AddInMemoryCollection(valeurs.Select(v => new KeyValuePair<string, string?>(v.Cle, v.Valeur))).Build();

    [Fact]
    public void Lettre_calculee_par_defaut_categorie_pour_les_societes_reglees()
    {
        var config = Config(("Production:CleOf:9", "ParCategorie"));
        Assert.Equal(ModeCleOf.Calculee, NumerotationDossiersDb2.Mode(config, 22));
        Assert.Equal(ModeCleOf.Calculee, NumerotationDossiersDb2.Mode(config, 8));
        Assert.Equal(ModeCleOf.ParCategorie, NumerotationDossiersDb2.Mode(config, 9));
        Assert.Equal(ModeCleOf.Calculee, NumerotationDossiersDb2.Mode(Config(), 9));
    }

    [Fact]
    public void Anciens_reglages_toujours_lus()
    {
        Assert.Equal(ModeCleOf.ParCategorie, NumerotationDossiersDb2.Mode(Config(("Production:CleOf", "ParCategorie")), 22));
        Assert.Equal(ModeCleOf.ParCategorie, NumerotationDossiersDb2.Mode(Config(("Production:CleOf:9", "PremierChiffreLibre")), 9));
    }

    [Fact]
    public void Categories_01_et_02_cle_fixe_les_autres_cle_calculee()
    {
        var calculee = NetPrint.Noyau.Compteurs.NumerosDossier.CleCalculee(96334, 915);
        Assert.Equal("3", NumerotationDossiersDb2.Preferee(ModeCleOf.ParCategorie, 96334, null, 915, "01"));
        Assert.Equal("4", NumerotationDossiersDb2.Preferee(ModeCleOf.ParCategorie, 96334, null, 915, "02"));
        Assert.Equal(calculee, NumerotationDossiersDb2.Preferee(ModeCleOf.ParCategorie, 96334, null, 915, "05"));
        Assert.Equal("K", NumerotationDossiersDb2.Preferee(ModeCleOf.ParCategorie, 96334, "K", 915, ""));   // clé du compteur
        Assert.Equal(calculee, NumerotationDossiersDb2.Preferee(ModeCleOf.Calculee, 96334, null, 915, "02"));
    }

    [Fact]
    public void OF_de_la_societe_22_avec_la_lettre_calculee()
    {
        // OF de la commande 93903/9 du client 411022 915 (numéro de la commande gardé, DOS005.POPT02 = O)
        var preferee = NumerotationDossiersDb2.Preferee(NumerotationDossiersDb2.Mode(Config(("Production:CleOf:9", "ParCategorie")), 22),
            93903, null, 915, "02");
        Assert.Equal(NetPrint.Noyau.Compteurs.NumerosDossier.CleCalculee(93903, 915), preferee);
        Assert.Matches("^[A-Z]$", preferee);
    }
}

using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Clé d'un nouvel OF réglée par société (Production:CleOf:<société>) : lettre calculée (GETCLE) par défaut, premier chiffre
// libre (RAUCLEF) pour les sociétés qui l'ont. Correctif du 20/11 : le réglage unique donnait « 1 » à un OF de la société 22.
public sealed class CleOfParSocieteTests
{
    private static IConfiguration Config(params (string Cle, string Valeur)[] valeurs) =>
        new ConfigurationBuilder().AddInMemoryCollection(valeurs.Select(v => new KeyValuePair<string, string?>(v.Cle, v.Valeur))).Build();

    [Fact]
    public void Lettre_calculee_par_defaut_chiffre_pour_les_societes_reglees()
    {
        var config = Config(("Production:CleOf:8", "PremierChiffreLibre"), ("Production:CleOf:9", "PremierChiffreLibre"));
        Assert.True(NumerotationDossiersDb2.CleCalculee(config, 22));
        Assert.True(NumerotationDossiersDb2.CleCalculee(config, 29));
        Assert.False(NumerotationDossiersDb2.CleCalculee(config, 8));
        Assert.False(NumerotationDossiersDb2.CleCalculee(config, 9));
        Assert.True(NumerotationDossiersDb2.CleCalculee(Config(), 8));
    }

    [Fact]
    public void Ancien_reglage_unique_toujours_lu() =>
        Assert.False(NumerotationDossiersDb2.CleCalculee(Config(("Production:CleOf", "PremierChiffreLibre")), 22));

    [Fact]
    public void OF_de_la_societe_22_avec_la_lettre_calculee()
    {
        // OF de la commande 93903/9 du client 411022 915 (numéro de la commande gardé, DOS005.POPT02 = O)
        var preferee = NumerotationDossiersDb2.Preferee(NumerotationDossiersDb2.CleCalculee(Config(("Production:CleOf:8", "PremierChiffreLibre")), 22),
            93903, null, 915);
        Assert.Equal(NetPrint.Noyau.Compteurs.NumerosDossier.CleCalculee(93903, 915), preferee);
        Assert.Matches("^[A-Z]$", preferee);
        Assert.Null(NumerotationDossiersDb2.Preferee(false, 93903, null, 915));   // société au chiffre : premier chiffre libre
    }
}

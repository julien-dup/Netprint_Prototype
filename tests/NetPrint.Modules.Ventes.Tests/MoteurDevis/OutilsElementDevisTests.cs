using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Alignement du 01/12 avec les éléments du dossier (9061, règle de David du 14/11) : avec une forme de découpe, un élément du
// devis n'a qu'une forme ; contrôlé seulement à la saisie d'un outil (un devis existant reste enregistrable)
public sealed class OutilsElementDevisTests
{
    [Fact]
    public void Pas_d_outil_supplementaire_avec_une_forme_de_decoupe()
    {
        Assert.Contains("(9061)", SaisieDevisService.ControlerFormeUnique("2", rang: 1, outil: 12, forme: 4567, 0, 0));
        Assert.Null(SaisieDevisService.ControlerFormeUnique("2", rang: 1, outil: 12, forme: 999_999, 0, 0));   // sans forme
        Assert.Null(SaisieDevisService.ControlerFormeUnique("2", rang: 1, outil: 0, forme: 4567, 12, 0));       // retrait permis
        Assert.Null(SaisieDevisService.ControlerFormeUnique("1", rang: 1, outil: 12, forme: 4567, 0, 0));       // outils FOU001P
    }

    [Fact]
    public void Forme_refusee_tant_qu_il_reste_des_outils_supplementaires()
    {
        Assert.Contains("Retirez d'abord", SaisieDevisService.ControlerFormeUnique("2", rang: 0, outil: 4567, forme: 0, 12, 0));
        Assert.Null(SaisieDevisService.ControlerFormeUnique("2", rang: 0, outil: 999_999, forme: 0, 12, 0));
        Assert.Null(SaisieDevisService.ControlerFormeUnique("2", rang: 0, outil: 4567, forme: 0, 0, 0));
    }
}

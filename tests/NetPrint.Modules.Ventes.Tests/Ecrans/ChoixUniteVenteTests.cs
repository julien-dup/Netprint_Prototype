using Bunit;
using NetPrint.Noyau.Unites;
using NetPrint.Web.Commun;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Listes d'unités de vente de tous les modules (revue du 17/11) : seuls les arguments de 2 caractères de la table UV,
// affichés « code · libellé », la valeur enregistrée reste le code ; une valeur enregistrée absente reste proposée (« code ? »)
public sealed class ChoixUniteVenteTests : ContexteEcran
{
    private static readonly (string Code, string Libelle)[] Unites = [("LC", "Le cent"), ("LM", "Le mille"), ("UN", "L'unité")];

    [Fact]
    public void Filtre_les_arguments_de_2_caracteres_un_par_code_tries()
    {
        var lues = new UniteDeVente[]
        {
            new("UN1", "Piece", 1), new("LM ", "Le Mille", 1000), new("LM1", "Thousand", 1000), new(".", ".", 1), new("..", "..", 1),
            new("LC", "Le cent", 100), new("LC", "Hundred", 100), new("25", "les 25", 25), new("UN", "L'Unité", 1),
        };

        var proposees = ListeUnitesVente.Filtrer(lues);

        Assert.Equal(["25", "LC", "LM", "UN"], proposees.Select(u => u.Code));   // ordre ordinal, le même partout
        Assert.Equal("Le cent", proposees[1].Libelle);
    }

    [Fact]
    public void Options_avec_valeur_inconnue_et_sans_vide()
    {
        Assert.Equal(["", "LM1 ?", "LC · Le cent", "LM · Le mille", "UN · L'unité"],
            ListeUnitesVente.Options(Unites, "LM1").Select(o => o.Texte));
        Assert.Equal(["", "LC", "LM", "UN"], ListeUnitesVente.Options(Unites, "LM").Select(o => o.Code));
        // Sans option vide : la valeur vide reste affichée telle quelle (pas de choix forcé de la première unité)
        Assert.Equal(["LC", "LM", "UN"], ListeUnitesVente.Options(Unites, "LC", avecVide: false).Select(o => o.Code));
        Assert.Equal(["", "LC", "LM", "UN"], ListeUnitesVente.Options(Unites, "", avecVide: false).Select(o => o.Code));
        // Unité gardée par un service avec le libellé « ? » (unité du devis absente de la table)
        Assert.Equal("ZZ ?", ListeUnitesVente.Texte("ZZ", ListeUnitesVente.Inconnue));
    }

    [Fact]
    public void Le_composant_affiche_code_et_libelle_et_renvoie_le_code()
    {
        var valeur = "XY";
        var ecran = Render<ChoixUniteVente>(p => p
            .Add(c => c.Unites, Unites)
            .Add(c => c.Valeur, valeur)
            .Add(c => c.ValeurChanged, v => valeur = v)
            .AddUnmatched("aria-label", "Unité"));

        var select = ecran.Find("select[aria-label='Unité']");
        Assert.Equal("XY", select.GetAttribute("value"));
        Assert.Equal(["", "XY ?", "LC · Le cent", "LM · Le mille", "UN · L'unité"],
            ecran.FindAll("option").Select(o => o.TextContent.Trim()));

        Changer(select, "LM");
        Assert.Equal("LM", valeur);
    }
}

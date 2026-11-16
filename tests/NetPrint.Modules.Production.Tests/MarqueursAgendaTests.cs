using static NetPrint.Modules.Production.Services.ReglesMarqueursAgenda;

namespace NetPrint.Modules.Production.Tests;

// Marqueurs Direct Planning (DIR200 pour le statut BAT d'un OF) et agenda EVE100 (rappel, profils), réécrits en .NET
public sealed class MarqueursAgendaTests
{
    private static LigneBag Ligne(string art = "A1", int docPrevus = 0, int docRecus = 0, int envoiPrevu = 0, int envoiReel = 0, int retour = 0,
        string action = "") => new(art, "", docPrevus, docRecus, envoiPrevu, envoiReel, retour, action);

    [Fact]
    public void Sans_bag_statut_1_ou_2_selon_le_BAT_demande()
    {
        Assert.Equal("1", StatutBatOf([], false)?.Statut);
        Assert.Equal("2", StatutBatOf([], true)?.Statut);
    }

    [Fact]
    public void Documents_attendus_recus_ou_envoi_prevu_en_attente()
    {
        Assert.Equal("2", StatutBatOf([Ligne(docPrevus: 20261101)], false)?.Statut);
        Assert.Equal("2", StatutBatOf([Ligne(docRecus: 20261101)], false)?.Statut);
        var prevu = StatutBatOf([Ligne(envoiPrevu: 20261110), Ligne("A2", envoiPrevu: 20261112)], false);
        Assert.Equal(("2", 20261112, 0), prevu);
    }

    [Fact]
    public void Bag_envoye_ou_a_modifier_statut_3_tous_OK_statut_4()
    {
        Assert.Equal(("3", 20261105, 0), StatutBatOf([Ligne(envoiReel: 20261105)], false));
        Assert.Equal("3", StatutBatOf([Ligne(envoiReel: 20261105, retour: 20261107, action: "M")], false)?.Statut);
        // Deux articles, un seul OK : pas encore 4 ; les deux OK : 4, date du dernier retour
        Assert.Null(StatutBatOf([Ligne(retour: 20261107, action: "O"), Ligne("A2", retour: 20261108)], false));
        Assert.Equal(("4", 0, 20261108), StatutBatOf([Ligne(retour: 20261107, action: "O"), Ligne("A2", retour: 20261108, action: "O")], false));
    }

    [Fact]
    public void Tous_OK_demande_chaque_article_et_aucune_ligne_a_modifier()
    {
        // ÉCART avec DIR200 : deux lignes OK du même article ne valent pas « tous OK » si l'autre article est à modifier
        Assert.Equal("3", StatutBatOf([Ligne(retour: 20261107, action: "O"), Ligne(retour: 20261108, action: "O"),
            Ligne("A2", retour: 20261108, action: "M")], false)?.Statut);
    }

    [Fact]
    public void Commentaire_pour_le_jour_sans_zero_de_tete()
    {
        Assert.Equal("Pour le  5/03/26", Pour(new DateOnly(2026, 3, 5)));
        Assert.Equal("Pour le", Pour(null));
    }

    [Fact]
    public void Texte_de_l_evenement() =>
        Assert.Equal("CLARINS 1234A Envoi prévu BAG", TexteEvenement("CLARINS", 1234, "A", "9001"));

    [Fact]
    public void Documents_recus_l_emportent_sur_le_reste() =>
        Assert.Equal("2", StatutBatOf([Ligne(docRecus: 20261101), Ligne("A2", retour: 20261108, action: "O")], false)?.Statut);

    [Theory]
    [InlineData("O", "1", 20261115, 20261114, 9.30)]
    [InlineData("O", "2", 20261115, 20261113, 9.30)]
    [InlineData("O", "5", 20261115, 20261116, 9.30)]
    [InlineData("O", "3", 20261115, 20261115, 0)]
    [InlineData("N", "1", 20261115, 0, 0)]
    public void Rappel_selon_DOS030(string gestion, string moment, int date, int dateRappel, double heureRappel) =>
        Assert.Equal((dateRappel, (decimal)heureRappel), Rappel(gestion, moment, date, 9.30m));

    [Fact]
    public void Profils_du_type_puis_fabricant_et_utilisateur_sans_double() =>
        Assert.Equal(["PROD1", "CHEF", "DLP"], ProfilsPrevenus(["PROD1", "", "CHEF", "", ""], "CHEF", "DLP"));
}

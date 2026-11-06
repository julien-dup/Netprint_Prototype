using NetPrint.Modules.Ventes.Moteur;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Lot S5e : recherche F4 des articles des frais annexes (SPF010R) : motifs des mots de la désignation (SPRQS),
// tri selon le critère prioritaire de l'écran SPF010C1, normalisation des saisies.
public class RechercheArticlesFraisTests
{
    [Fact]
    public void Motifs_mots_contenus_et_commence_par()
    {
        Assert.Equal(new[] { "%carte%", "visite%" }, RechercheArticlesFrais.Motifs("  Carte   VISITE* "));
    }

    [Fact]
    public void Motifs_echappe_les_jokers_SQL_et_ignore_l_etoile_seule()
    {
        Assert.Equal(new[] { "%10\\%%", "%a\\_b%" }, RechercheArticlesFrais.Motifs("10% * a_b"));
        Assert.Empty(RechercheArticlesFrais.Motifs(null));
    }

    [Fact]
    public void Designation_cherchee_dans_ADES_et_19_descriptifs()
    {
        var zones = RechercheArticlesFrais.ZonesDesignation;
        Assert.Equal(20, zones.Length);
        Assert.Equal(new[] { "ADES", "ADESC1", "ADESC9", "ADES10", "ADES19" }, new[] { zones[0], zones[1], zones[9], zones[10], zones[19] });
    }

    [Fact]
    public void Tri_selon_le_critere_prioritaire()
    {
        Assert.Equal(TriArticlesFrais.Article, RechercheArticlesFrais.Tri(new CriteresArticleFrais()));
        Assert.Equal(TriArticlesFrais.Famille, RechercheArticlesFrais.Tri(new CriteresArticleFrais(SousFamille: "02", Article: "AB")));
        Assert.Equal(TriArticlesFrais.Article, RechercheArticlesFrais.Tri(new CriteresArticleFrais(Article: "AB", CompteClient: 12)));
        Assert.Equal(TriArticlesFrais.Client, RechercheArticlesFrais.Tri(new CriteresArticleFrais(CompteGeneral: 411000, CompteClient: 12, ReferenceImprime: "R")));
        // compte général seul : pas de positionnement client dans SPF010R (POSCLI = 0)
        Assert.Equal(TriArticlesFrais.ReferenceImprime, RechercheArticlesFrais.Tri(new CriteresArticleFrais(CompteGeneral: 411000, ReferenceImprime: "R")));
        Assert.Equal(TriArticlesFrais.Designation, RechercheArticlesFrais.Tri(new CriteresArticleFrais(Hauteur: 29.7m, Modele: 5)));
        Assert.Equal(TriArticlesFrais.Designation, RechercheArticlesFrais.Tri(new CriteresArticleFrais(Designation: "carte", Modele: 5)));
        Assert.Equal(TriArticlesFrais.Modele, RechercheArticlesFrais.Tri(new CriteresArticleFrais(Modele: 5)));
    }

    [Fact]
    public void Normaliser_majuscules_sauf_designation()
    {
        var c = RechercheArticlesFrais.Normaliser(new CriteresArticleFrais(" a1", "b ", " fr-12 ", -1, -2, " ref ", -3, " Carte DE "));
        Assert.Equal(new CriteresArticleFrais("A1", "B", "FR-12", 0, 0, "REF", 0, "carte de"), c);
    }
}

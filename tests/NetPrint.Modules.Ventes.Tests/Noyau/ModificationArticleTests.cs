using NetPrint.Noyau.Articles;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Tests.Noyau;

// Modification, clôture et réactivation d'un article : règles, puis écritures sur un article d'essai de Clarins (411100 376),
// remis dans son état d'origine à la fin
public class ModificationArticleTests
{
    // Article de Clarins sans stock ni nomenclature (NP11F de test) ; 111484 a du stock
    private const string ArticleEssai = "111485";
    private const string ArticleAvecStock = "111484";

    [Fact]
    public void Droits_PRT000P1()
    {
        Assert.Equal(DroitsArticle.Tous, DroitsArticle.Lire(null));
        Assert.Equal(new DroitsArticle(false, false, false), DroitsArticle.Lire(["**", "", "", ""]));
        Assert.Equal(new DroitsArticle(true, false, true), DroitsArticle.Lire(["", "", "**", ""]));
    }

    [Fact]
    public void Controles_de_la_saisie()
    {
        ModificationArticle Saisie() => new() { Designation = "Étiquette", Unite = "LM" };
        ArticlesService.ControlerSaisie(Saisie(), controleReference: true);
        Assert.Equal("La désignation doit être renseignée.",
            Assert.Throws<RegleMetierException>(() => ArticlesService.ControlerSaisie(new ModificationArticle { Unite = "LM" }, false)).Message);
        Assert.Throws<RegleMetierException>(() => ArticlesService.ControlerSaisie(new ModificationArticle { Designation = "x" }, false));
        var reference = Saisie(); reference.ReferenceImprimee = "A/B";
        ArticlesService.ControlerSaisie(reference, controleReference: false);
        Assert.StartsWith("La référence imprimé ne doit pas contenir", Assert.Throws<RegleMetierException>(() => ArticlesService.ControlerSaisie(reference, true)).Message);
        var description = Saisie(); description.DescriptionCommerciale = string.Join('\n', Enumerable.Repeat("ligne", 20));
        Assert.Throws<RegleMetierException>(() => ArticlesService.ControlerSaisie(description, false));
        var large = Saisie(); large.DescriptionTechnique = new string('x', 41);
        Assert.Throws<RegleMetierException>(() => ArticlesService.ControlerSaisie(large, false));
    }

    [Fact]
    public void Seules_les_zones_changees_sont_ecrites()
    {
        var origine = ArticlesDb2.ZonesModifiables.ToDictionary(z => z.Colonne, z => (object?)(z.Colonne.StartsWith("ADPR") || z.Colonne is "APVENT" or "APRVT" ? 0m : ""));
        (origine["ADES"], origine["AUNITE"], origine["ADPRAA"], origine["ADPRMM"], origine["ADPRJJ"]) = (" Étiquette ", "lm", 2024m, 2m, 30m);
        var m = new ModificationArticle { Designation = "Étiquette", Unite = "LM", Origine = origine, DatePrixRevientLue = null };
        // Désignation retaillée, unité mise en majuscules, date invalide non touchée : rien à écrire
        Assert.Empty(ArticlesDb2.ZonesModifiees(m));
        m.Designation = "Nouvelle";
        m.PrixVente = 1.5m;
        Assert.Equal(["ADES", "APVENT"], ArticlesDb2.ZonesModifiees(m).Select(z => z.Colonne));
        m.DatePrixRevient = new DateOnly(2026, 11, 8);
        Assert.Equal([2026, 11, 8], ArticlesDb2.ZonesModifiees(m).Where(z => z.Colonne.StartsWith("ADPR")).Select(z => (int)z.Valeur!));
    }

    [Fact]
    public void Zones_modifiables()
    {
        // Identité et vente, 5 classements, 19 + 19 lignes de description ; jamais le type, la famille ni le client
        var colonnes = ArticlesDb2.ZonesModifiables.Select(z => z.Colonne).ToList();
        Assert.Equal(colonnes.Count, colonnes.Distinct().Count());
        Assert.Contains("ADES", colonnes);
        Assert.Contains("ADET19", colonnes);
        Assert.Contains("ADES19", colonnes);
        Assert.DoesNotContain("ATYPEA", colonnes);
        Assert.DoesNotContain("AFAM", colonnes);
        Assert.DoesNotContain("ACLI", colonnes);
    }

    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() =>
            Task.FromResult(new UtilisateurConnecte("NP11", BaseDeTest.Societe, "TEST", BaseDeTest.CompteGeneral));
    }

    private static ArticlesService Service() => new(new ArticlesDb2(BaseDeTest.Configuration), new Utilisateur());

    [FactDb2]
    public async Task Cloture_refusee_avec_du_stock()
    {
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => Service().CloturerAsync(ArticleAvecStock, ""));
        Assert.Equal("Impossible de clôturer cet article : stock > 0 ou réservation en cours.", ex.Message);
    }

    [FactDb2Ecriture]
    public async Task Modification_puis_conflit_entre_deux_postes()
    {
        var service = Service();
        var origine = await service.PreparerModificationAsync(ArticleEssai, "");
        Assert.NotNull(origine);
        try
        {
            var m = (await service.PreparerModificationAsync(ArticleEssai, ""))!;
            var autrePoste = (await service.PreparerModificationAsync(ArticleEssai, ""))!;
            m.Designation = "Essai NetPrint " + DateTime.Now.ToString("HHmmss");
            m.DescriptionCommerciale = "Ligne 1 d'essai\nLigne 2 d'essai";
            m.PrixVente = 12.34m;
            await service.ModifierAsync(m);

            var relu = (await service.LireAsync(ArticleEssai, ""))!;
            Assert.Equal(m.Designation, relu.Designation);
            Assert.Equal(["Ligne 1 d'essai", "Ligne 2 d'essai"], relu.DescriptionCommerciale);
            Assert.Equal(12.34m, relu.PrixVente);

            // L'autre poste avait ouvert l'article avant : sa modification est refusée
            autrePoste.Designation = "Autre poste";
            var conflit = await Assert.ThrowsAsync<RegleMetierException>(() => service.ModifierAsync(autrePoste));
            Assert.StartsWith("L'article a été modifié par un autre poste", conflit.Message);
        }
        finally
        {
            // Remise des valeurs d'origine (la saisie relue porte les valeurs actuelles comme verrou)
            var remise = (await service.PreparerModificationAsync(ArticleEssai, ""))!;
            (remise.Designation, remise.DescriptionCommerciale, remise.PrixVente) = (origine.Designation, origine.DescriptionCommerciale, origine.PrixVente);
            await service.ModifierAsync(remise);
        }
        Assert.Equal(origine.Designation, (await service.LireAsync(ArticleEssai, ""))!.Designation);
    }

    [FactDb2Ecriture]
    public async Task Cloture_puis_reactivation()
    {
        var service = Service();
        Assert.Equal("", (await service.LireAsync(ArticleEssai, ""))!.Statut);
        try
        {
            await service.CloturerAsync(ArticleEssai, "");
            Assert.Equal("Clôturé", (await service.LireAsync(ArticleEssai, ""))!.Statut);
            await Assert.ThrowsAsync<RegleMetierException>(() => service.CloturerAsync(ArticleEssai, ""));
        }
        finally
        {
            await service.ReactiverAsync(ArticleEssai, "");
        }
        Assert.Equal("", (await service.LireAsync(ArticleEssai, ""))!.Statut);
    }
}

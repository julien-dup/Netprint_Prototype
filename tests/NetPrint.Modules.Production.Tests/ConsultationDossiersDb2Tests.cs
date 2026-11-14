using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;

namespace NetPrint.Modules.Production.Tests;

// Lecture réelle sur NP11F (lecture seule) : société 9, OF 96334/4 (12 articles soldés pour la commande 96334/8, même n°).
public sealed class ConsultationDossiersDb2Tests
{
    private const int Societe = 9;
    private static ConsultationDossiersDb2 Donnees => new(BaseDeTest.Configuration);

    [FactDb2]
    public async Task Le_n_d_un_OF_donne_l_OF_et_sa_commande_servie()
    {
        var r = await Donnees.RechercherAsync(Societe, new CriteresDossiers { Numero = 96334, AvecSoldes = true }, default);
        var of = Assert.Single(r.Lignes);
        Assert.Equal(TypeDossier.Of, of.Type);
        Assert.Equal("4", of.Cle);
        Assert.True(of.Solde);
        Assert.True(of.NombreArticles >= 5);
        Assert.Equal(96334, of.PremiereCommande?.Numero);
        Assert.Equal("8", of.PremiereCommande?.Cle);
        Assert.True(of.QuantiteFabriquee > 0);
    }

    [FactDb2]
    public async Task Les_soldes_sont_exclus_par_defaut()
    {
        var r = await Donnees.RechercherAsync(Societe, new CriteresDossiers { Numero = 96334 }, default);
        Assert.Empty(r.Lignes);
    }

    [FactDb2]
    public async Task Recherche_par_commande_servie_et_par_article()
    {
        var parCommande = await Donnees.RechercherAsync(Societe, new CriteresDossiers { Commande = 96334, AvecSoldes = true }, default);
        Assert.Contains(parCommande.Lignes, d => d.Numero == 96334 && d.Cle == "4");
        var parArticle = await Donnees.RechercherAsync(Societe, new CriteresDossiers { Article = "674763", AvecSoldes = true }, default);
        Assert.Contains(parArticle.Lignes, d => d.Numero == 96334 && d.Cle == "4");
    }

    [FactDb2]
    public async Task Fiche_de_l_OF_entete_articles_et_chapitres_de_la_societe()
    {
        var f = await Donnees.LireAsync(Societe, 96334, "4", null, default);
        Assert.NotNull(f);
        Assert.Equal(TypeDossier.Of, f.Entete.Type);
        Assert.Equal(411002, f.Entete.CompteGeneral);
        Assert.Equal(87, f.Entete.CompteClient);
        Assert.Equal(43916, f.Entete.Devis);
        Assert.True(f.Articles.Count >= 5);
        Assert.All(f.Articles, a => Assert.Equal(96334, a.Commande?.Numero));
        Assert.Contains(f.Articles, a => a.Article == "674763");
        Assert.Equal("DOS500", f.Chapitres[0].Code);
        Assert.Contains(f.Chapitres, c => c.Code == "DOS591");
        Assert.Contains(f.Chapitres, c => c.Code == "GAMME");
        Assert.DoesNotContain(f.Chapitres, c => c.Code is "DOS590" or "DOSDIR");
    }

    [FactDb2]
    public async Task Fiche_refusee_pour_une_commande_ou_un_autre_representant()
    {
        Assert.Null(await Donnees.LireAsync(Societe, 96334, "8", null, default));    // la commande servie (type 3 ou 4)
        Assert.Null(await Donnees.LireAsync(Societe, 96334, "4", 999, default));     // représentant imposé qui n'est pas le sien
        Assert.NotNull(await Donnees.LireAsync(Societe, 96334, "4", 108, default));
    }

    [FactDb2]
    public async Task OF_qui_servent_une_commande()
    {
        var ofs = await Donnees.OfsDeLaCommandeAsync(Societe, 96334, "8", null, default);
        var of = Assert.Single(ofs, o => o.Of.Numero == 96334 && o.Of.Cle == "4");
        Assert.True(of.Ouvert);
        Assert.True(of.Solde);
        Assert.True(of.NombreArticles >= 5);
        Assert.Equal("production/dossiers/96334/4", of.Url);
        // Représentant imposé qui n'est pas celui de l'OF : rien n'est montré
        Assert.DoesNotContain(await Donnees.OfsDeLaCommandeAsync(Societe, 96334, "8", 999, default), o => o.Of.Numero == 96334 && o.Of.Cle == "4");
        Assert.Contains(await Donnees.OfsDeLaCommandeAsync(Societe, 96334, "8", 108, default), o => o.Of.Numero == 96334 && o.Of.Cle == "4");
    }

    [FactDb2]
    public async Task Type_de_cout_du_devis_lu_pour_le_lien_vers_le_devis()
    {
        var f = await Donnees.LireAsync(Societe, 96334, "4", null, default);
        Assert.Contains(f!.Entete.TypeCoutDevis, new[] { "C", "T" });
    }

    // Tous les chapitres repris se lisent sans erreur SQL sur un OF réel (contenu vide accepté : peu de données de test)
    [FactDb2]
    public async Task Chapitres_de_l_OF_lus_sans_erreur()
    {
        var chapitres = new ChapitresDossierDb2(BaseDeTest.Configuration);
        foreach (var code in new[] { "EXP040", "DOS520", "DOS530", "DOS540", "DOS570", "DOS560", "DOS550", "DOS595", "ARC100", "DOS596",
                     "DOSREP", "DOSMAQ", "DOSAFC", "GAMME" })
        {
            var tableaux = await chapitres.LireAsync(Societe, 96334, "4", code, null, default);
            Assert.NotNull(tableaux);
            Assert.NotEmpty(tableaux);
            Assert.All(tableaux, t => Assert.All(t.Lignes, l => Assert.Equal(t.Colonnes.Count, l.Count)));
        }
        // Données présentes sur cet OF (sondées le 13/11) : un élément, une matière, trois lignes de texte libre, la gamme
        Assert.Single((await chapitres.LireAsync(Societe, 96334, "4", "DOS520", null, default))![0].Lignes);
        Assert.NotEmpty((await chapitres.LireAsync(Societe, 96334, "4", "DOS596", null, default))![0].Lignes);
        Assert.Equal(2, (await chapitres.LireAsync(Societe, 96334, "4", "GAMME", null, default))![0].Lignes.Count);
        Assert.Null(await chapitres.LireAsync(Societe, 96334, "4", "DOS520", 999, default));   // autre représentant
        Assert.Empty((await chapitres.LireAsync(Societe, 96334, "4", "DOS590", null, default))!);  // hors périmètre
    }

    // Facturation automatique (F13) : seulement pour une commande simple (type 1)
    [FactDb2]
    public async Task En_tete_de_facturation_d_une_commande_simple_seulement()
    {
        var e = await Donnees.EnteteFacturationAsync(8, 62400, "1", null, default);
        Assert.NotNull(e);
        Assert.True(e.CompteGeneral > 0);
        Assert.Null(await Donnees.EnteteFacturationAsync(8, 69315, "2", null, default));   // un OF
    }
}

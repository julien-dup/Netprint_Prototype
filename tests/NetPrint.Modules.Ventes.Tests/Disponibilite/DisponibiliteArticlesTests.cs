using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.Disponibilite;

// Règles de la disponibilité article (navigateur logistique, commande ouverte) : contrôles des critères et calculs
public class DisponibiliteArticlesTests
{
    // ---------- Contrôles (procédure Controle du navigateur) ----------
    public static TheoryData<CriteresDisponibilite, string> CriteresRefuses() => new()
    {
        { new() { CompteGeneral = 411100, Article = "A", ReferenceImprimee = "R" },
          "Vous ne pouvez pas renseigner l'article avec la référence imprimée, le code onglet, le n° de produit, le n° d'OF ou le n° de commande." },
        { new() { CompteGeneral = 411100, Article = "A", Of = 12 },
          "Vous ne pouvez pas renseigner l'article avec la référence imprimée, le code onglet, le n° de produit, le n° d'OF ou le n° de commande." },
        { new() { CompteGeneral = 411100, ReferenceImprimee = "R", Onglet = "X" },
          "Vous ne pouvez pas renseigner la référence imprimée avec le code onglet, le n° de produit, le n° d'OF ou le n° de commande." },
        { new() { CompteGeneral = 411100, CompteClient = 20, Produit = 5, Commande = 9 },
          "Vous ne pouvez pas renseigner le n° de produit avec le code onglet, le n° d'OF ou le n° de commande." },
        { new() { CompteGeneral = 411100, Of = 1, Commande = 2 }, "Vous ne pouvez pas renseigner le n° d'OF avec le n° de commande." },
        { new() { CompteGeneral = 411100, CompteClient = 20, Archive = true },
          "L'article, la référence imprimée, le n° de commande ou l'OF doit être renseigné." },
        { new() { CompteGeneral = 411100, Article = "A", NumeroAppel = "X" }, "Le client doit être renseigné." },
        { new() { CompteGeneral = 411100, Produit = 5 }, "Le compte auxiliaire doit être renseigné." },
    };

    [Theory]
    [MemberData(nameof(CriteresRefuses))]
    public void Criteres_refuses(CriteresDisponibilite c, string message) =>
        Assert.Equal(message, Assert.Throws<RegleMetierException>(() => DisponibiliteArticlesService.Controler(c)).Message);

    public static TheoryData<CriteresDisponibilite> CriteresAcceptes() => new()
    {
        new() { CompteGeneral = 411100, CompteClient = 20 },
        new() { CompteGeneral = 411100, Article = "349473" },
        new() { CompteGeneral = 411100, Of = 66414 },
        new() { CompteGeneral = 411100, Commande = 68278, Archive = true },
        new() { CompteGeneral = 411100, CompteClient = 20, Onglet = "X", NumeroAppel = "A1" },
        new() { CompteGeneral = 411100, CompteClient = 20, Produit = 5 },
    };

    [Theory]
    [MemberData(nameof(CriteresAcceptes))]
    public void Criteres_acceptes(CriteresDisponibilite c) => DisponibiliteArticlesService.Controler(c);

    // ---------- Calculs (CommandeOuverteModifParcours, Traitement_appels, Proc_ReqNA, TotauxArticle) ----------
    private static readonly ArticleDispoBrut Art = new("A1", "", "Étiquette", 0, "", "", "", "", 0, 0);

    private static OfDispoBrut Of(int numero, int commande, long lancee, long fabriquee, bool solde = false, bool bloque = false) =>
        new("A1", "", numero, "2", commande, commande == 0 ? "" : "9", lancee, fabriquee, solde, 20261201, "", bloque);

    private static LotDispoBrut Lot(string lot, long quantite, string type = "M") => new("A1", "", lot, type, quantite);

    private static LigneDispoBrute Appel(int commande, int ligne, long quantite, long livree, int dateConfirmee, string statut = "1",
        bool soldee = false) =>
        new("A1", "", commande, "9", ligne, statut, soldee, quantite, livree, 0, "", 0, dateConfirmee, dateConfirmee, 10m, "MI",
            false, false, 0, "");

    [Fact]
    public void Totaux_d_un_OF_avec_stock_en_cours_et_appels()
    {
        var a = DisponibiliteArticlesService.ComposerArticle(Art,
            [Of(100, 500, lancee: 10_000, fabriquee: 4_000)],
            [Lot("001002", 3_000), Lot("001002", 500, "S"), Lot("777777", 200)],
            [Appel(500, 2, 2_000, 0, 20261210), Appel(500, 3, 1_500, 500, 20261205), Appel(500, 1, 50_000, 0, 20261101, statut: "3")])!;

        var of = Assert.Single(a.Ofs);
        Assert.Equal(6_000, of.EnCours);
        Assert.Equal(3_000, of.Stock);
        Assert.Equal(3_000 + 6_000 - 3_000, of.Disponible);
        // Appels dans l'ordre des dates confirmées, puis la ligne « à la demande »
        Assert.Equal([3, 2, 1], of.Lignes.Select(l => l.NumeroLigne));
        Assert.Equal([2_000L, 0L, null], of.Lignes.Select(l => l.StockApres));
        Assert.Equal(0, of.Lignes[2].Reste);

        Assert.Equal(new TotauxDisponibilite(EnCours: 6_000, ResteALivrer: 3_000, Stock: 3_200, Disponible: 6_200,
            Surplus: 500, Qualite: 0, Avance: 0), a.Totaux);
        Assert.Equal(200, a.StockHorsOf);
    }

    [Fact]
    public void Lot_bloque_compte_dans_le_stock_mais_pas_dans_le_disponible()
    {
        var a = DisponibiliteArticlesService.ComposerArticle(Art,
            [Of(100, 500, lancee: 10_000, fabriquee: 4_000, bloque: true)], [Lot("001002", 3_000)],
            [Appel(500, 1, 1_000, 0, 20261210)])!;

        var of = Assert.Single(a.Ofs);
        Assert.True(of.LotBloque);
        Assert.Equal(-1_000, of.Disponible);
        Assert.Equal(-1_000, of.Lignes[0].StockApres);
        Assert.Equal(3_000, a.Totaux.Stock);
        Assert.Equal(-1_000, a.Totaux.Disponible);
    }

    [Fact]
    public void Lignes_sans_OF_partent_du_stock_restant()
    {
        var a = DisponibiliteArticlesService.ComposerArticle(Art,
            [Of(100, 500, lancee: 0, fabriquee: 0, solde: true)], [Lot("001002", 5_000)],
            [Appel(500, 1, 1_000, 0, 20261201), Appel(600, 1, 3_000, 0, 20261215), Appel(601, 1, 2_500, 0, 20261220)])!;

        Assert.Equal(4_000, a.Ofs[0].Disponible);
        Assert.Equal([600, 601], a.NonAffectees.Select(l => l.Commande.Numero));
        Assert.Equal([1_000L, -1_500L], a.NonAffectees.Select(l => l.StockApres));
        Assert.Equal(6_500, a.Totaux.ResteALivrer);
        Assert.Equal(-1_500, a.Totaux.Disponible);
    }

    [Fact]
    public void Lignes_sans_OF_comptent_l_en_cours_des_OF()
    {
        var a = DisponibiliteArticlesService.ComposerArticle(Art,
            [Of(100, 0, lancee: 6_000, fabriquee: 0)], [], [Appel(600, 1, 1_000, 0, 20261215)])!;
        Assert.Equal(5_000, a.NonAffectees[0].StockApres);
        Assert.Equal(5_000, a.Totaux.Disponible);
    }

    [Fact]
    public void Appels_classes_par_date_effective_date_saisie_a_defaut()
    {
        // Ligne ancienne : date saisie (DNDATB) à 0, seule la date DNDLIV est renseignée
        var ancienne = Appel(500, 1, 1_000, 0, 20261231) with { DateSaisie = 0 };
        var confirmee = Appel(500, 2, 1_000, 0, 20261201) with { DateSaisie = 20261120 };
        var a = DisponibiliteArticlesService.ComposerArticle(Art, [Of(100, 500, 0, 0)], [Lot("001002", 1_500)], [ancienne, confirmee])!;

        var lignes = a.Ofs[0].Lignes;
        Assert.Equal([2, 1], lignes.Select(l => l.NumeroLigne));
        Assert.Equal([500L, -500L], lignes.Select(l => l.StockApres));
        Assert.Equal(new DateOnly(2026, 11, 20), lignes[0].DateLivraison);
        Assert.Equal(new DateOnly(2026, 12, 1), lignes[0].DateConfirmee);
        Assert.Equal(new DateOnly(2026, 12, 31), lignes[1].DateLivraison);
        Assert.Null(lignes[1].DateConfirmee);
    }

    [Fact]
    public void Appel_rattache_a_une_ligne_d_origine()
    {
        var a = DisponibiliteArticlesService.ComposerArticle(Art, [Of(100, 500, 0, 0)], [],
            [Appel(500, 2, 100, 0, 20261201) with { LigneOrigine = 1 }, Appel(500, 3, 100, 0, 20261202),
             Appel(500, 1, 1_000, 0, 20261101, statut: "3")])!;
        Assert.Equal([true, false, false], a.Ofs[0].Lignes.Select(l => l.EstAppel));
        Assert.True(a.Ofs[0].Lignes[2].ALaDemande);
    }

    [Fact]
    public void Commande_soldee_ou_sous_traitee_non_modifiable()
    {
        var a = DisponibiliteArticlesService.ComposerArticle(Art, [], [],
            [Appel(600, 1, 100, 0, 20261201) with { CommandeModifiable = false }, Appel(601, 1, 100, 0, 20261201)])!;
        Assert.Equal([false, true], a.NonAffectees.Select(l => l.CommandeModifiable));
    }

    [Fact]
    public void Commande_servie_par_deux_OF_rattachee_au_premier()
    {
        var a = DisponibiliteArticlesService.ComposerArticle(Art,
            [Of(100, 500, 1_000, 0), Of(101, 500, 1_000, 0)], [], [Appel(500, 1, 800, 0, 20261201)])!;

        Assert.Single(a.Ofs[0].Lignes);
        Assert.Empty(a.Ofs[1].Lignes);
        Assert.Equal(800, a.Totaux.ResteALivrer);
    }

    [Fact]
    public void Article_sans_OF_ni_ligne_ouverte_ignore() =>
        Assert.Null(DisponibiliteArticlesService.ComposerArticle(Art, [], [Lot("777777", 10)],
            [Appel(500, 1, 100, 0, 20261201, statut: "3", soldee: true)]));

    // ---------- Marques, BAG, commentaires, mouvements (Proc_Marqueurs, ZonesBAG, traitement_commentaires) ----------
    public static TheoryData<string, string, int, int, string?, string?> Marques() => new()
    {
        { "SUP", "1", 0, 0, "OK", "vert" },
        { "SUP", "2", 0, 0, "Cde", "rouge" },
        { "SUP", "3", 20261205, 0, "05/12", "rouge" },
        { "SUP", "3", 0, 0, "Att. liv.", "rouge" },
        { "SUP", "4", 20261205, 20261208, "08/12", "vert" },
        { "SUP", "4", 20261205, 0, null, null },
        { "SUP", "5", 20261205, 20261207, "07/12", "violet" },
        { "SUP", "5", 20261205, 0, "Partiel", "violet" },
        { "IMP", "1", 0, 0, "EC", "violet" },
        { "IMP", "2", 20261210, 0, "OK", "vert" },
        { "FAC", "2", 20261210, 0, "OK", "vert" },
        { "FAC", "3", 0, 0, null, null },
        { "FAC", "5", 0, 0, null, null },
    };

    [Theory]
    [MemberData(nameof(Marques))]
    public void Marques_comme_le_navigateur(string marque, string statut, int date1, int date2, string? texte, string? ton)
    {
        var m = DisponibiliteArticlesService.Marque(new(100, "2", marque, statut, date1, date2, ""));
        Assert.Equal(texte, m?.Texte);
        Assert.Equal(ton, m?.Ton);
    }

    [Fact]
    public void Marques_BAG_commentaires_et_mouvements_rattaches()
    {
        var bag = new EtatBag(2, new(2026, 11, 2), null, new(2026, 11, 4), null, "");
        var complements = new DisponibiliteArticlesService.Complements(
            new[] { new MarqueBrute(100, "2", "FAC", "1", 0, 0, ""), new MarqueBrute(100, "2", "SUP", "1", 0, 0, "") }.ToLookup(m => (m.Numero, m.Cle)),
            new Dictionary<(int, string, string, string), EtatBag> { [(100, "2", "A1", "")] = bag },
            new[]
            {
                new CommentaireBrut("A1", "", 500, "9", 0, 10, "pour toute la commande"),
                new CommentaireBrut("A1", "", 500, "9", 2, 11, "ancien"),
                new CommentaireBrut("A1", "", 500, "9", 2, 12, "le plus récent"),
            }.ToLookup(c => (c.Article, c.Indice)),
            new[]
            {
                new MouvementBrut("A1", "", "001002", 20261110, "EX", "Expédition", "S", 400, 77, "AP1", 0, 500, "9"),
                new MouvementBrut("A1", "", "001002", 20261112, "RE", "Retour", "E", 50, 78, "", 0, 0, ""),
            }.ToLookup(m => (m.Article, m.Indice, m.Lot)));

        var a = DisponibiliteArticlesService.ComposerArticle(Art, [Of(100, 500, 1_000, 0)], [],
            [Appel(500, 2, 100, 0, 20261201), Appel(500, 3, 100, 0, 20261202)], complements)!;

        var of = a.Ofs[0];
        Assert.Equal(["Papier", "Façonnage"], of.Marques.Select(m => m.Atelier));
        Assert.Same(bag, of.Bag);
        Assert.Equal([-400L, 50L], of.Mouvements.Select(m => m.Quantite));
        Assert.Equal(new CleCommande(500, "9"), of.Mouvements[0].Commande);   // mouvement de BL
        Assert.Null(of.Mouvements[1].Commande);
        Assert.Equal(["le plus récent", "pour toute la commande"], of.Lignes.Select(l => l.Commentaire));
    }

    [Fact]
    public void Commentaire_de_commande_plus_recent_que_celui_de_la_ligne()
    {
        var complements = DisponibiliteArticlesService.Complements.Aucun with
        {
            Commentaires = new[]
            {
                new CommentaireBrut("A1", "", 500, "9", 2, 11, "ligne"),
                new CommentaireBrut("A1", "", 500, "9", 0, 15, "commande, plus récent"),
            }.ToLookup(c => (c.Article, c.Indice)),
        };
        var a = DisponibiliteArticlesService.ComposerArticle(Art, [], [], [Appel(500, 2, 100, 0, 20261201)], complements)!;
        Assert.Equal("commande, plus récent", a.NonAffectees[0].Commentaire);
    }

    [Fact]
    public void BAG_et_marques_en_double_sans_erreur()
    {
        var bag = new EtatBag(1, null, null, null, null, "");
        var brut = new DonneesDisponibilite([Art], [Of(100, 0, 1_000, 0)], [], [])
        {
            Bags = [new BagBrut(100, "2", "A1", "", bag), new BagBrut(100, "2", "A1", "", bag)],
            Marques = [new MarqueBrute(100, "2", "SUP", "1", 0, 0, ""), new MarqueBrute(100, "2", "SUP", "2", 0, 0, "")],
            MouvementsTronques = true,
        };
        var (articles, tronque) = DisponibiliteArticlesService.Composer(brut);
        Assert.Single(articles[0].Ofs[0].Marques);
        Assert.True(tronque);
    }

    // ---------- Analyses (AppelNonCouvert, StockAlerte, AnalyseReappro) ----------
    private static DisponibiliteArticle Analyse(long dispo = 0, long stock = 0, long enCours = 0, long surplus = 0, long alerte = 0,
        long reappro = 0, params (long? StockApres, DateOnly Date)[] appels)
    {
        var lignes = appels.Select(x => new LigneDisponibilite(new CleCommande(500, "9"), "", 1, false, true, false, true, "", null, x.Date,
            null, 10, 0, 10, 0, 0, 1m, "MI", false, false, x.StockApres)).ToList();
        return new("A1", "", "", "", 0, "", "", "", alerte, reappro,
            new TotauxDisponibilite(enCours, 0, stock, dispo, surplus, 0, 0), [], lignes, 0);
    }

    [Fact]
    public void Appels_non_couverts_a_la_date_d_arrete()
    {
        var arrete = new DateOnly(2026, 12, 15);
        Assert.True(DisponibiliteArticlesService.Retenu(Analyse(appels: [(-10, new(2026, 12, 15))]), AnalyseDisponibilite.AppelsNonCouverts, arrete, false));
        Assert.False(DisponibiliteArticlesService.Retenu(Analyse(appels: [(-10, new(2026, 12, 16))]), AnalyseDisponibilite.AppelsNonCouverts, arrete, false));
        Assert.False(DisponibiliteArticlesService.Retenu(Analyse(appels: [(0, new(2026, 12, 1))]), AnalyseDisponibilite.AppelsNonCouverts, arrete, false));
        // Surplus compté : il couvre l'appel
        Assert.False(DisponibiliteArticlesService.Retenu(Analyse(surplus: 20, appels: [(-10, new(2026, 12, 1))]), AnalyseDisponibilite.AppelsNonCouverts, arrete, true));
        var service = new DisponibiliteArticlesService(null!, null!, null!);
        Assert.Equal("La date d'arrêté doit être renseignée.", Assert.Throws<RegleMetierException>(
            () => service.Analyser([], AnalyseDisponibilite.AppelsNonCouverts, null, false)).Message);
    }

    [Fact]
    public void Stock_alerte_et_reappro_avec_ou_sans_surplus()
    {
        Assert.True(DisponibiliteArticlesService.Retenu(Analyse(dispo: -1), AnalyseDisponibilite.StockAlerte, null, false));
        Assert.True(DisponibiliteArticlesService.Retenu(Analyse(dispo: 50, alerte: 100), AnalyseDisponibilite.StockAlerte, null, false));
        Assert.False(DisponibiliteArticlesService.Retenu(Analyse(dispo: 50, surplus: 60, alerte: 100), AnalyseDisponibilite.StockAlerte, null, true));
        Assert.False(DisponibiliteArticlesService.Retenu(Analyse(stock: 10), AnalyseDisponibilite.Reappro, null, false));
        // Réappro sur ce qui est livrable : disponible + reste à livrer (ici reste 0)
        Assert.True(DisponibiliteArticlesService.Retenu(Analyse(dispo: 30, stock: 10, enCours: 20, reappro: 50), AnalyseDisponibilite.Reappro, null, false));
        Assert.False(DisponibiliteArticlesService.Retenu(Analyse(dispo: 30, stock: 10, enCours: 20, surplus: 30, reappro: 50), AnalyseDisponibilite.Reappro, null, true));
        // Lot bloqué : stock 1 000 mais rien de livrable
        Assert.True(DisponibiliteArticlesService.Retenu(Analyse(dispo: 0, stock: 1_000, reappro: 500), AnalyseDisponibilite.Reappro, null, false));
    }

    // ---------- Commande ferme (CommandeFermeNew, Traitement_AppelsCdeFerme, TotauxOFNew) ----------
    private static MouvementCommandeBrut Mvt(int commande, string code, long quantite, string lot = "001002") =>
        new("A1", "", lot, commande, "9", code, quantite);

    [Fact]
    public void Commande_ferme_stock_du_lot_consomme_par_les_commandes_successives()
    {
        List<OfDispoBrut> ofs = [Of(100, 500, 3_000, 3_000, solde: true), Of(100, 501, 2_000, 2_000, solde: true)];
        List<LotDispoBrut> lots = [Lot("001002", 2_500), Lot("001002", 2_500, "P"), Lot("001002", 300, "S")];
        List<LigneDispoBrute> lignes = [Appel(500, 1, 2_000, 0, 20261201), Appel(501, 1, 1_000, 0, 20261202), Appel(700, 1, 400, 0, 20261203)];
        List<MouvementCommandeBrut> mvts = [Mvt(500, "MS", 3_000), Mvt(501, "MS", 2_000), Mvt(500, "EX", -1_500), Mvt(501, "EX", -1_000), Mvt(0, "PI", -50)];

        var ouverte = DisponibiliteArticlesService.ComposerArticle(Art, ofs, lots, lignes)!;
        var a = DisponibiliteArticlesService.ComposerFerme(ouverte, ofs, lots, lignes, mvts);

        Assert.Empty(a.Ofs);
        Assert.Equal(ouverte.Totaux, a.Totaux);
        Assert.Equal([500, 501, 700], a.Commandes.Select(c => c.Commande.Numero));
        var premiere = a.Commandes[0];
        Assert.Equal(2_500, premiere.Ofs[0].Stock);
        Assert.Equal((3_000L, 1_500L), (premiere.Ofs[0].Fabrique, premiere.Ofs[0].Livre));
        Assert.Equal(500, premiere.Lignes[0].StockApres);
        // La deuxième commande voit ce que la première a laissé sur le lot
        Assert.Equal(500, a.Commandes[1].Ofs[0].Stock);
        Assert.Equal(-500, a.Commandes[1].Lignes[0].StockApres);
        // Commande servie par aucun OF : pas de stock hors OF au dépôt principal
        Assert.Equal("Sans OF", Assert.Single(a.Commandes[2].Ofs).Libelle);
        Assert.Equal(-400, a.Commandes[2].Lignes[0].StockApres);
        // Récapitulatif : l'OF sert deux commandes
        var recap = Assert.Single(a.RecapitulatifOfs);
        Assert.Equal((2, 5_000L, -50L, 2_500L, 300L), (recap.NombreCommandes, recap.Fabrique, recap.Ajustements, recap.Livre, recap.Surplus));
    }

    [Fact]
    public void Commande_ferme_sans_OF_servie_par_le_stock_hors_OF_et_commande_close_ecartee()
    {
        List<OfDispoBrut> ofs = [Of(100, 0, 1_000, 1_000, solde: true)];
        List<LotDispoBrut> lots = [Lot("001002", 100), Lot("001002", 100, "P"), Lot("777777", 5_000, "P")];
        List<LigneDispoBrute> lignes = [Appel(700, 1, 400, 0, 20261203), Appel(701, 1, 4_800, 0, 20261204)];
        // Commande 400 seulement livrée depuis le lot de l'OF (EX) : close, non reprise
        List<MouvementCommandeBrut> mvts = [Mvt(400, "EX", -900)];
        var ouverte = DisponibiliteArticlesService.ComposerArticle(Art, ofs, lots, lignes)!;
        var a = DisponibiliteArticlesService.ComposerFerme(ouverte, ofs, lots, lignes, mvts);
        Assert.Equal([700, 701], a.Commandes.Select(c => c.Commande.Numero));
        Assert.Equal(4_600, a.Commandes[0].Lignes[0].StockApres);
        Assert.Equal(-200, a.Commandes[1].Lignes[0].StockApres);
    }

    [Fact]
    public void Commande_ferme_lot_bloque_hors_stock_de_la_commande()
    {
        List<OfDispoBrut> ofs = [Of(100, 500, 1_000, 1_000, solde: true, bloque: true)];
        List<LotDispoBrut> lots = [Lot("001002", 1_000), Lot("001002", 1_000, "P")];
        List<LigneDispoBrute> lignes = [Appel(500, 1, 400, 0, 20261201)];
        var ouverte = DisponibiliteArticlesService.ComposerArticle(Art, ofs, lots, lignes)!;
        var a = DisponibiliteArticlesService.ComposerFerme(ouverte, ofs, lots, lignes, []);
        Assert.Equal(1_000, a.Commandes[0].Ofs[0].Stock);
        Assert.Equal(-400, a.Commandes[0].Lignes[0].StockApres);
        Assert.Empty(a.RecapitulatifOfs);
    }

    // ---------- Critères secondaires (P_NAV1C : PSTAT1-3, PINIAP, PINITFAB) ----------
    [Fact]
    public void Criteres_secondaires_dans_la_selection_des_articles()
    {
        var c = new CriteresDisponibilite
        {
            CompteGeneral = 411100, CompteClient = 20, CodeStat1 = "01", CodeStat3 = "ARM", Approvisionneur = "VP", Fabricant = "SG",
        };
        var (sql, valeurs) = DisponibiliteArticlesDb2.Articles("NP11F", 8, c);
        Assert.Contains("A.ASTA1 = ?", sql);
        Assert.DoesNotContain("A.ASTA2", sql);
        Assert.Contains("A.ASTA3 = ?", sql);
        Assert.Contains("A.AINIAP = ?", sql);
        Assert.Contains("A.AINIT = ? OR EXISTS (SELECT 1 FROM NP11F.MOD010 P", sql);
        Assert.Equal([8, 411100, 20, "01", "ARM", "VP", "SG", "SG"], valeurs);
        Assert.Equal(sql.Count(x => x == '?'), valeurs.Length);
    }

    [Fact]
    public void Garde_fou_de_10_000_lignes()
    {
        var articles = Enumerable.Range(0, 6_000).Select(i => Art with { Article = $"A{i}" }).ToList();
        var lignes = articles.Select(a => Appel(500, 1, 10, 0, 20261201) with { Article = a.Article }).ToList();
        var (resultat, tronque) = DisponibiliteArticlesService.Composer(new(articles, [], [], lignes));
        Assert.True(tronque);
        Assert.True(resultat.Count * 2 <= LimitesRecherche.Maximum);
    }
}

// Intégration DB2, lecture seule : article d'essai 349473 du client 411100 20 (société 8)
public class DisponibiliteArticlesDb2Tests(ITestOutputHelper sortie)
{
    private static readonly DisponibiliteArticlesDb2 Donnees = new(BaseDeTest.Configuration);

    [FactDb2(Skip = "DONNÉES DB2 (03/12) : jeu d'essai de la base de test changé, test à revoir. Échec : Assert.Contains() Failure: Filter not matched in collection ")]
    public async Task Article_d_essai_349473()
    {
        var c = new CriteresDisponibilite { CompteGeneral = 411100, CompteClient = 20, Article = "349473" };
        var brut = await Donnees.LireAsync(BaseDeTest.Societe, c, default);
        var a = DisponibiliteArticlesService.ComposerArticle(Assert.Single(brut.Articles), [.. brut.Ofs], [.. brut.Lots], [.. brut.Lignes]);
        Assert.NotNull(a);
        foreach (var of in a.Ofs)
            sortie.WriteLine($"OF {of.Libelle} lancé {of.QuantiteLancee} en cours {of.EnCours} stock {of.Stock} dispo {of.Disponible} " +
                $"bloqué {of.LotBloque} soldé {of.Solde} : {of.Lignes.Count} lignes");
        sortie.WriteLine($"Sans OF : {a.NonAffectees.Count} lignes ; totaux {a.Totaux}");

        // L'OF 66414/2 est soldé mais garde du stock (lot 664142 : 1 230 000 au dépôt magasin le 06/11/2026)
        Assert.Contains(a.Ofs, o => o.Numero == 66414 && o.Stock > 0);
        Assert.DoesNotContain(a.Ofs, o => o.Solde && o.Stock == 0 && o.Lignes.All(l => l.Soldee));
        Assert.Equal(a.Ofs.Sum(o => o.Stock) + a.StockHorsOf, a.Totaux.Stock);
    }

    [FactDb2]
    public async Task Article_d_essai_avec_mouvements_marques_et_bag()
    {
        var c = new CriteresDisponibilite { CompteGeneral = 411100, CompteClient = 20, Article = "349473", Archive = true, AvecMouvements = true };
        var debut = DateTime.Now;
        var brut = await Donnees.LireAsync(BaseDeTest.Societe, c, default);
        var (articles, _) = DisponibiliteArticlesService.Composer(brut);
        var a = Assert.Single(articles);
        sortie.WriteLine($"{a.Ofs.Count} OF, {a.Ofs.Sum(o => o.Mouvements.Count)} mouvements, {brut.Marques.Count} marques, " +
            $"{brut.Bags.Count} BAG, {brut.Commentaires.Count} commentaires, {(DateTime.Now - debut).TotalSeconds:N1} s");
        // Lot 132302 (OF 13230/2) : entrées MS et sorties EX qui se compensent ; son stock magasin est nul
        var of = Assert.Single(a.Ofs, o => o.Numero == 13230);
        Assert.NotEmpty(of.Mouvements);
        Assert.Equal(0, of.Stock);
    }

    [FactDb2(Skip = "DONNÉES DB2 (03/12) : jeu d'essai de la base de test changé, test à revoir. Échec : Assert.Single() Failure: The collection did not contain any matching items ")]
    public async Task Marque_papier_de_l_OF_69300()
    {
        // OF 69300/2, article 391728 : dernière marque SUP au statut 2 (papier à commander) en base de test
        var c = new CriteresDisponibilite { CompteGeneral = 411100, CompteClient = 20, Article = "391728", Archive = true };
        var (articles, _) = DisponibiliteArticlesService.Composer(await Donnees.LireAsync(BaseDeTest.Societe, c, default));
        var of = Assert.Single(Assert.Single(articles).Ofs, o => o.Numero == 69300);
        var papier = Assert.Single(of.Marques, m => m.Atelier == "Papier");
        Assert.Equal("Cde", papier.Texte);
    }

    [FactDb2]
    public async Task Commande_ferme_client_Chanel()
    {
        // Chanel (411100 11, société 8) est en commande ferme (AA0003.CDTCDE = 1)
        var client = await Donnees.LireClientAsync(BaseDeTest.Societe, 411100, 11, default);
        Assert.True(client?.CommandeFerme);
        var c = new CriteresDisponibilite { CompteGeneral = 411100, CompteClient = 11, Presentation = PresentationDisponibilite.CommandeFerme };
        var debut = DateTime.Now;
        var brut = await Donnees.LireAsync(BaseDeTest.Societe, c, default);
        var (articles, tronque) = DisponibiliteArticlesService.Composer(brut, commandeFerme: true);
        sortie.WriteLine($"{articles.Count} articles, {articles.Sum(a => a.Commandes.Count)} commandes, " +
            $"{articles.Sum(a => a.RecapitulatifOfs.Count)} récapitulatifs d'OF, {brut.MouvementsParCommande.Count} cumuls de mouvements, " +
            $"tronqué {tronque}, {(DateTime.Now - debut).TotalSeconds:N1} s");
        Assert.NotEmpty(articles);
        Assert.All(articles, a => Assert.Empty(a.Ofs));
        Assert.Contains(articles, a => a.Commandes.Count > 0);
    }

    [FactDb2]
    public async Task Listes_et_recherche_par_approvisionneur()
    {
        var listes = await Donnees.LireListesAsync(BaseDeTest.Societe, 411100, 20, default);
        Assert.NotEmpty(listes.CodesStat1);
        Assert.NotEmpty(listes.Approvisionneurs);
        var appro = listes.Approvisionneurs[0];
        var tous = await Donnees.LireAsync(BaseDeTest.Societe, new() { CompteGeneral = 411100, CompteClient = 20 }, default);
        var filtres = await Donnees.LireAsync(BaseDeTest.Societe, new() { CompteGeneral = 411100, CompteClient = 20, Approvisionneur = appro }, default);
        sortie.WriteLine($"{listes.CodesStat1.Count}/{listes.CodesStat2.Count}/{listes.CodesStat3.Count} codes stat., approvisionneurs " +
            $"{string.Join(", ", listes.Approvisionneurs)} ; {appro} : {filtres.Articles.Count} articles sur {tous.Articles.Count}");
        Assert.True(filtres.Articles.Count <= tous.Articles.Count);
    }

    [FactDb2]
    public async Task Client_deduit_de_l_article_et_de_l_OF()
    {
        // 349473 existe aussi chez le client 411100 521 : la recherche par article seul demande alors le client
        var parArticle = await Donnees.DeduireClientsAsync(BaseDeTest.Societe, new() { Article = "349473" }, default);
        Assert.Contains((411100, 20), parArticle);
        // L'OF 66414 existe avec deux clés pour deux clients (66414/2 : 411100 20, 66414/Z : 411100 521)
        var parOf = await Donnees.DeduireClientsAsync(BaseDeTest.Societe, new() { Of = 66414 }, default);
        Assert.Contains((411100, 20), parOf);
        var parCommande = await Donnees.DeduireClientsAsync(BaseDeTest.Societe, new() { Commande = 68278 }, default);
        Assert.Equal((411100, 20), Assert.Single(parCommande));
    }

    [FactDb2]
    public async Task Recherche_par_client_s_execute()
    {
        var c = new CriteresDisponibilite { CompteGeneral = 411100, CompteClient = 20 };
        var debut = DateTime.Now;
        var brut = await Donnees.LireAsync(BaseDeTest.Societe, c, default);
        var (articles, tronque) = DisponibiliteArticlesService.Composer(brut);
        sortie.WriteLine($"{brut.Articles.Count} articles lus, {articles.Count} affichés, tronqué {tronque}, " +
            $"{brut.Ofs.Count} lignes d'OF, {brut.Lignes.Count} lignes de commande, {(DateTime.Now - debut).TotalSeconds:N1} s");
        Assert.NotEmpty(articles);
    }
}

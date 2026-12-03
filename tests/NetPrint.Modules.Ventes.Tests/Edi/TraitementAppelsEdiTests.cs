using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle;
using Xunit.Abstractions;
using static NetPrint.Modules.Ventes.Services.TraitementAppelsEdiService;

namespace NetPrint.Modules.Ventes.Tests.Edi;

// Traitement manuel d'un appel EDI (lot 2) : réponses comparées aux appels existants, contrôles du WinDev, cumul de stock
public class TraitementAppelsEdiTests
{
    private static readonly DateOnly J = new(2026, 12, 1);
    private static readonly CleCommande Cde = new(90002, "9");

    private static BlocAppelEdi Bloc(long stock = 100, IReadOnlyList<MouvementBlocEdi>? mouvements = null, params ReponseEdi[] reponses) =>
        new("90002/X/90002/9/1", 90002, "X", Cde, 1, "DIOR", 10m, "PC", stock, 0, mouvements ?? [], reponses);

    private static TraitementAppelEdi Traitement(long emballage = 10, ModeTraitementEdi mode = ModeTraitementEdi.Reponse, params BlocAppelEdi[] blocs) =>
        new(TableauBordEdiTests.Ligne() with { EmballagePar = emballage }, mode, null, blocs, []);

    private static SaisieTraitementEdi Saisie(params SaisieReponseEdi[] reponses) =>
        new() { Blocs = [new SaisieBlocEdi { Cle = "90002/X/90002/9/1", Reponses = [.. reponses] }] };

    private static SaisieReponseEdi R(int ligne, int? qte, DateOnly? date) => new() { NumeroLigne = ligne, Quantite = qte, Date = date };

    [Fact]
    public void Nouvelle_reponse_cree_un_appel()
    {
        var (ops, erreurs, avert) = Planifier(Traitement(blocs: Bloc()), Saisie(R(0, 20, J), R(0, null, null)));

        Assert.Empty(erreurs);
        Assert.Empty(avert);
        var op = Assert.Single(ops);
        Assert.Equal((TypeOperation.Creer, 0, 20, (DateOnly?)J), (op.Type, op.NumeroLigne, op.Quantite, op.Date));
    }

    [Fact]
    public void Reponse_existante_modifiee_en_place_inchangee_ignoree_videe_supprimee_apres_confirmation()
    {
        var bloc = Bloc(100, null, new ReponseEdi(Cde, 3, 20, J, 0, false, 0), new ReponseEdi(Cde, 4, 30, J.AddDays(1), 0, false, 0),
            new ReponseEdi(Cde, 5, 10, J.AddDays(2), 0, false, 0));
        var t = Traitement(blocs: bloc);
        var s = Saisie(R(3, 20, J.AddDays(3)), R(4, 30, J.AddDays(1)), R(5, 0, J.AddDays(2)));

        var (ops, erreurs, avert) = Planifier(t, s);
        Assert.Empty(erreurs);
        Assert.Equal([(TypeOperation.Modifier, 3), (TypeOperation.Supprimer, 5)], ops.Select(o => (o.Type, o.NumeroLigne)));
        Assert.Equal(AvertissementsEdi.Suppression, Assert.Single(avert).Zone);

        s.AvertissementsAcceptes.Add(AvertissementsEdi.Suppression);
        Assert.Empty(Planifier(t, s).Avertissements);
    }

    [Fact]
    public void Controles_du_WinDev()
    {
        var t = Traitement(blocs: Bloc(1000));
        Assert.Contains(Planifier(t, Saisie(R(0, 20, null))).Erreurs, e => e.Message.Contains("date doit être renseignée"));
        Assert.Contains(Planifier(t, Saisie(R(0, null, J))).Erreurs, e => e.Message.Contains("réponse doit être renseignée"));
        Assert.Contains(Planifier(t, Saisie(R(0, 10, J), R(0, 20, J))).Erreurs, e => e.Message.Contains("identiques"));
        Assert.Contains(Planifier(t, Saisie(Enumerable.Range(1, 6).Select(i => R(0, 10, J.AddDays(i))).ToArray())).Erreurs,
            e => e.Message.Contains("5 réponses au plus"));
        Assert.Contains(Planifier(t, Saisie()).Erreurs, e => e.Message == "Au moins une réponse doit être saisie.");
        Assert.Contains(Planifier(Traitement(0, blocs: Bloc()), Saisie(R(0, 10, J))).Erreurs, e => e.Message.Contains("emballage de l'article est égal à 0"));
        Assert.Equal(AvertissementsEdi.Emballage, Assert.Single(Planifier(t, Saisie(R(0, 15, J))).Avertissements).Zone);
        Assert.Contains(Planifier(Traitement(blocs: []), Saisie()).Erreurs, e => e.Message.Contains("Aucun OF"));
    }

    [Fact]
    public void Appel_livre_ou_dans_un_OPR_ne_se_modifie_plus()
    {
        var t = Traitement(blocs: Bloc(100, null, new ReponseEdi(Cde, 3, 20, J, 5, false, 0), new ReponseEdi(Cde, 4, 20, J.AddDays(1), 0, false, 77)));

        var (ops, erreurs, _) = Planifier(t, Saisie(R(3, 25, J), R(4, 20, J.AddDays(1))));

        Assert.Empty(ops);
        Assert.Contains(erreurs, e => e.Message.Contains("ligne 3 est soldé, livré ou dans un OPR"));
        // Inchangés, absents de la saisie : pas supprimés
        Assert.Empty(Planifier(t, Saisie()).Operations);
    }

    [Fact]
    public void Message_de_suppression_retire_les_appels_modifiables_seulement()
    {
        var t = Traitement(10, ModeTraitementEdi.Suppression,
            Bloc(100, null, new ReponseEdi(Cde, 3, 20, J, 0, false, 0), new ReponseEdi(Cde, 4, 20, J, 20, true, 0)));

        var (ops, _, avert) = Planifier(t, new SaisieTraitementEdi());

        Assert.Equal([3], ops.Select(o => o.NumeroLigne));
        Assert.Equal(AvertissementsEdi.Suppression, Assert.Single(avert).Zone);
    }

    [Fact]
    public void Stock_negatif_cause_par_la_reponse_bloque()
    {
        // Stock 100, une commande de 60 le 05/12, 50 à fabriquer le 10/12
        MouvementBlocEdi[] mouvements = [new(J.AddDays(4), "Commande client", 7, -60, 40, false), new(J.AddDays(9), "Fabrication en cours", 0, 50, 90, false)];
        var bloc = Bloc(100, mouvements);

        Assert.Null(ControleStock(bloc, [R(0, 40, J)]));                    // 100 − 40 − 60 = 0
        Assert.Equal(J.AddDays(4), ControleStock(bloc, [R(0, 50, J)]));     // −10 le 05/12
        Assert.Null(ControleStock(bloc, [R(0, 90, J.AddDays(9))]));         // le 10/12 : 100 − 60 + 50 − 90 = 0
    }

    [Fact]
    public void Deficit_deja_present_ne_bloque_pas_une_reponse_qui_ne_l_aggrave_pas()
    {
        // Appel existant de la ligne EDI (ligne 3, 80) déjà compté dans les mouvements ; stock 50 : déjà −30
        MouvementBlocEdi[] mouvements = [new(J, "CDE-1", 3, -80, -30, true)];
        var bloc = Bloc(50, mouvements, new ReponseEdi(Cde, 3, 80, J, 0, false, 0));

        Assert.Null(ControleStock(bloc, [R(3, 60, J)]));                     // −10 : mieux qu'avant
        Assert.Equal(J, ControleStock(bloc, [R(3, 90, J)]));                 // −40 : pire
    }

    [Fact]
    public void Empreinte_change_si_un_appel_ou_un_bloc_change()
    {
        var r = new ReponseEdi(Cde, 3, 20, J, 0, false, 0);
        var e = Traitement(blocs: Bloc(100, null, r)).Empreinte;

        Assert.Equal(e, Traitement(blocs: Bloc(100, null, r)).Empreinte);
        Assert.NotEqual(e, Traitement(blocs: Bloc(100, null, r with { Quantite = 25 })).Empreinte);
        Assert.NotEqual(e, Traitement(blocs: Bloc(100, null, r, new ReponseEdi(Cde, 4, 5, J, 0, false, 0))).Empreinte);
        Assert.NotEqual(e, Traitement(blocs: []).Empreinte);
    }

    [Fact]
    public void Emballage_controle_seulement_sur_les_quantites_creees_ou_changees()
    {
        var t = Traitement(blocs: Bloc(1000, null, new ReponseEdi(Cde, 3, 15, J, 0, false, 0)));

        Assert.Empty(Planifier(t, Saisie(R(3, 15, J), R(0, 20, J.AddDays(1)))).Avertissements);
        var avert = Planifier(t, Saisie(R(3, 15, J), R(0, 25, J.AddDays(1)), R(0, 35, J.AddDays(2)))).Avertissements;
        var a = Assert.Single(avert);   // un seul code, les deux quantités citées
        Assert.Contains("25", a.Message);
        Assert.Contains("35", a.Message);
    }

    [Fact]
    public void Reste_a_fabriquer_sans_date_compte_a_la_fin()
    {
        MouvementBlocEdi[] mouvements = [new(null, "Fabrication en cours", 0, 50, 50, false)];
        Assert.Equal(J, ControleStock(Bloc(0, mouvements), [R(0, 30, J)]));
    }

    // ---------- Analyse automatique (lot 3) ----------

    private static BlocAppelEdi BlocOf(int of, int commande, long stock, params MouvementBlocEdi[] m) =>
        new($"{of}/X/{commande}/9/1", of, "X", new CleCommande(commande, "9"), 1, "DIOR", 10m, "PC", stock, 0, m, []);

    [Fact]
    public void Repartition_sur_les_blocs_dans_l_ordre_au_disponible_a_date()
    {
        // OF 1 : stock 30, une commande de 10 le 03/12 ; OF 2 : stock 0, 100 à fabriquer le 10/12
        var t = Traitement(blocs:
        [
            BlocOf(1, 101, 30, new MouvementBlocEdi(J.AddDays(2), "Commande client", 5, -10, 20, false)),
            BlocOf(2, 102, 0, new MouvementBlocEdi(J.AddDays(9), "Fabrication en cours", 0, 100, 100, false)),
        ]);

        Assert.Equal([(1, 20)], Repartir(t, J, 50).Select(x => (x.Bloc.Of, x.Quantite)));             // le 01/12 : 20 au plus
        Assert.Equal([(1, 20), (2, 30)], Repartir(t, J.AddDays(10), 50).Select(x => (x.Bloc.Of, x.Quantite)));
        Assert.Equal([(1, 15)], Repartir(t, J.AddDays(10), 15).Select(x => (x.Bloc.Of, x.Quantite)));
        Assert.Empty(Repartir(Traitement(blocs: [BlocOf(1, 101, 0)]), J, 10));
    }

    [Fact]
    public void Deux_blocs_du_meme_OF_se_partagent_le_lot()
    {
        var t = Traitement(blocs: [BlocOf(1, 101, 30), BlocOf(1, 102, 30)]);

        Assert.Equal([(101, 30)], Repartir(t, J, 50).Select(x => (x.Bloc.Commande.Numero, x.Quantite)));
    }

    [Fact]
    public void Deux_commandes_du_meme_OF_les_lignes_existantes_de_l_autre_comptent()
    {
        // Lot de 30 ; la commande 101 a déjà une ligne ouverte de 20 : il reste 10 pour tout le lot
        var t = Traitement(blocs:
        [
            BlocOf(1, 101, 30, new MouvementBlocEdi(J, "Commande client", 5, -20, 10, false)),
            BlocOf(1, 102, 30),
        ]);

        Assert.Equal(10, Repartir(t, J, 50).Sum(x => x.Quantite));
    }

    [Fact]
    public void Creux_avant_la_prochaine_fabrication_limite_le_disponible()
    {
        // Stock 50, commande de 50 le 03/12, fabrication de 100 le 06/12 : rien de libre le 01/12
        var t = Traitement(blocs: [BlocOf(1, 101, 50,
            new MouvementBlocEdi(J.AddDays(2), "Commande client", 5, -50, 0, false),
            new MouvementBlocEdi(J.AddDays(5), "Fabrication en cours", 0, 100, 100, false))]);

        Assert.Empty(Repartir(t, J, 30));
        Assert.Equal(30, Repartir(t, J.AddDays(5), 30).Single().Quantite);
    }

    [Fact]
    public void Surplus_compte_seulement_pour_la_famille_01_et_parts_a_l_emballage()
    {
        var bloc = BlocOf(1, 101, 100) with { Surplus = 40 };
        var hors01 = new TraitementAppelEdi(TableauBordEdiTests.Ligne() with { Famille = "02", EmballagePar = 1 }, ModeTraitementEdi.Reponse, null, [bloc], []);
        var f01 = hors01 with { Ligne = hors01.Ligne with { Famille = "01" } };
        Assert.Equal(60, Repartir(hors01, J, 500).Single().Quantite);
        Assert.Equal(100, Repartir(f01, J, 500).Single().Quantite);

        // Emballage par 25, demande de 500 (multiple) : 60 disponibles → 50
        var emb = hors01 with { Ligne = hors01.Ligne with { EmballagePar = 25 } };
        Assert.Equal(50, Repartir(emb, J, 500).Single().Quantite);
    }

    [Fact]
    public void Lignes_prises_par_l_analyse()
    {
        var l = TableauBordEdiTests.Ligne();   // appel, en attente, nouvelle commande, assistante CD
        Assert.True(AvertissementsEdi.Analysable(l, "cd"));
        Assert.True(AvertissementsEdi.Analysable(l with { Statut = "NC" }, "CD"));
        Assert.False(AvertissementsEdi.Analysable(l, "RM"));
        Assert.False(AvertissementsEdi.Analysable(l, ""));
        Assert.False(AvertissementsEdi.Analysable(l with { Statut = "VA" }, "CD"));
        Assert.False(AvertissementsEdi.Analysable(l with { TypeMessage = "2" }, "CD"));
        Assert.False(AvertissementsEdi.Analysable(l with { Contrat = "" }, "CD"));
    }

    [Fact]
    public void Blocs_composes_avec_cumul_et_appels_rattaches()
    {
        BlocEdiBrut[] blocs = [new(90001, "X", 90001, "9", 1, "DIOR", 10m, "PC", 110, 0), new(90011, "X", 90011, "9", 1, "DIOR", 10m, "PC", 0, 0)];
        MouvementEdiBrut[] mouvements =
        [
            new(90001, "X", 90001, "9", 2, 1, 5, new DateOnly(2026, 6, 1), "CDE-TST-T1-1"),
            new(90011, "X", 90011, "9", 2, 1, 3, new DateOnly(2026, 6, 1), "APP-T1"),
            new(90011, "X", 0, "", 0, 0, 100, new DateOnly(2026, 5, 20), ""),
        ];
        LienEdiBrut[] liens = [new(90001, "9", 2, 1, 5, 0, new DateOnly(2026, 6, 1), false, 0), new(70000, "A", 4, 1, 9, 9, null, true, 0)];

        var t = Composer(TableauBordEdiTests.Ligne(), ModeTraitementEdi.Reponse, blocs, mouvements, liens);

        Assert.Equal(2, t.Blocs.Count);
        var b1 = t.Blocs[0];
        Assert.Equal(105, b1.Mouvements.Single().Cumul);
        Assert.True(b1.Mouvements.Single().AppelDeLaLigneEdi);
        Assert.Equal(2, Assert.Single(b1.Reponses).NumeroLigne);
        var b2 = t.Blocs[1];
        Assert.Equal(["Fabrication en cours", "APP-T1"], b2.Mouvements.Select(m => m.Libelle));
        Assert.Equal([100L, 97L], b2.Mouvements.Select(m => m.Cumul));
        Assert.Empty(b2.Reponses);
        Assert.Equal(70000, Assert.Single(t.AutresAppels).Commande.Numero);
    }

    // ---------- Affectations LATYPE = 'S' des articles AOPT8 (lot 9) ----------

    private static readonly BlocEdiBrut[] BlocsAffectation =
        [new(90002, "X", 90002, "9", 1, "DIOR", 10m, "PC", 100, 30), new(90012, "X", 90012, "9", 1, "DIOR", 10m, "PC", 50, 0)];

    [Fact]
    public void Affectation_retiree_du_lot_source_et_ajoutee_a_la_commande_destinataire()
    {
        // 40 du lot de l'OF 90002 affectés à la commande 90012 (surplus du lot : 25) ; 5 de plus par une seconde affectation
        var (stocks, surplus, affectees) = Affecter(BlocsAffectation,
            [new(90002, "X", 40, 90012, "9", 25, 75), new(90002, "X", 5, 90012, "9", 25, 75)]);
        Assert.Equal([55L, 50L], stocks);
        Assert.Equal([5L, 0L], surplus);        // surplus d'abord, une fois par lot : 30 − 25 (le lot n'a que 25 de surplus)
        Assert.Equal([0L, 45L], affectees);
        // Ignorées : commande destinataire sans ligne « à la demande », lot vide, sans destinataire (même avec un bloc destinataire)
        var (s2, _, a2) = Affecter(BlocsAffectation,
            [new(90002, "X", 40, 90012, "9", 25, 75, DestinationValide: false), new(90002, "X", 40, 90012, "9", 0, 0),
             new(90002, "X", 40, 0, "", 25, 75)]);
        Assert.Equal([100L, 50L], s2);
        Assert.Equal([0L, 0L], a2);
        // Commande destinataire d'un autre client (pas de bloc ici) : le stock quitte quand même la source ; source sans bloc :
        // seule la destination reçoit
        var (s3, _, a3) = Affecter(BlocsAffectation, [new(90002, "X", 40, 90099, "9", 25, 75), new(90077, "X", 7, 90012, "9", 0, 7)]);
        Assert.Equal([60L, 50L], s3);
        Assert.Equal([0L, 7L], a3);
    }

    [Fact]
    public void Ligne_Affectation_du_jour_dans_le_cumul_et_le_controle_de_stock()
    {
        var jour = new DateOnly(2026, 12, 1);
        MouvementEdiBrut[] mouvements = [new(90012, "X", 90012, "9", 3, 1, 5, jour, "DU JOUR"), new(90012, "X", 90012, "9", 2, 1, 75, jour.AddDays(3), "APP")];
        var t = Composer(TableauBordEdiTests.Ligne(), ModeTraitementEdi.Reponse, BlocsAffectation, mouvements, [], 0,
            [new(90002, "X", 40, 90012, "9", 25, 75)], jour);

        var source = t.Blocs[0];
        Assert.Equal((60L, 5L), (source.Stock, source.Surplus));
        var destination = t.Blocs[1];
        // Affectation après les mouvements du jour
        Assert.Equal([("DU JOUR", -5L, 45L), ("Affectation", 40L, 85L), ("APP", -75L, 10L)], destination.Mouvements.Select(m => (m.Libelle, m.Quantite, m.Cumul)));
        Assert.True(destination.Mouvements[1].Affectation && destination.Mouvements[1].Date == jour);
        // Sans l'affectation, 50 − 80 serait négatif ; avec elle, 20 de plus restent appelables, pas 21
        Assert.Null(ControleStock(destination, [R(0, 10, jour.AddDays(5))]));
        Assert.Equal(jour.AddDays(5), ControleStock(destination, [R(0, 11, jour.AddDays(5))]));
        Assert.Equal(jour, ControleStock(source, [R(0, 61, jour)]));   // le lot source a perdu les 40 affectés
    }

    [Fact]
    public void Refus_selon_la_ligne_EDI()
    {
        Assert.Null(Refus(TableauBordEdiTests.Ligne()));
        Assert.Contains("Commande ferme", Refus(TableauBordEdiTests.Ligne(contrat: "")));
        Assert.Contains("supprimée", Refus(TableauBordEdiTests.Ligne(statut: "SU")));
        Assert.Contains("Client non trouvé", Refus(TableauBordEdiTests.Ligne() with { CompteClient = 0 }));
        Assert.Contains("Article non trouvé", Refus(TableauBordEdiTests.Ligne() with { Article = "" }));
        Assert.Contains("entièrement livré", Refus(TableauBordEdiTests.Ligne(liees: 1, qteLiee: 5, qteLivree: 5)));
    }

    [Fact]
    public void Nouvel_appel_avec_numero_date_d_appel_et_adresse_de_l_EDI()
    {
        var a = new LigneSaisie { NumeroAdresse = 2, AdresseRue1 = "RUE DE LA LIGNE A LA DEMANDE" };
        var l = TableauBordEdiTests.Ligne();
        PreparerAppel(a, l, 5, new OperationEdi(TypeOperation.Creer, null, Cde, 0, 20, J, ""));

        Assert.Equal((20, (DateOnly?)J, "4302458036-10", l.DateCommande), (a.Quantite, a.DateLivraison, a.NumeroAppel, a.DateAppel));
        Assert.Equal((5, false, ""), (a.NumeroAdresse, a.AdresseSiege, a.AdresseRue1));

        var b = new LigneSaisie { NumeroAdresse = 2 };
        PreparerAppel(b, l, 0, new OperationEdi(TypeOperation.Creer, null, Cde, 0, 20, J, ""));
        Assert.Equal(2, b.NumeroAdresse);   // pas de n° d'adresse EDI : celle de la ligne à la demande
        Assert.Equal(15, TraitementAppelsEdiDb2.Tronquer("12345678901234-10", 15).Length);
    }
}

// NP11F, société 8 : données d'essai TSTAOT (commandes 90001 à 90015 du client 411100 20, lignes EDI 9999001 à 9999004)
public class TraitementAppelsEdiDb2Tests(ITestOutputHelper sortie)
{
    private static readonly TraitementAppelsEdiDb2 Donnees = new(BaseDeTest.Configuration);

    [FactDb2(Skip = "DONNÉES DB2 (03/12) : jeu d'essai de la base de test changé, test à revoir. Échec : Assert.Contains() Failure: Filter not matched in collection ")]
    public async Task Blocs_de_l_article_et_appels_rattaches()
    {
        var (depots, surplus) = await Donnees.DepotsAsync(BaseDeTest.Societe, default);
        Assert.Contains(1, depots);
        var (blocs, mouvements) = await Donnees.LireBlocsAsync(BaseDeTest.Societe, 411100, 20, "TSTAOT1", "", depots, surplus, default);

        sortie.WriteLine(string.Join("\n", blocs));
        Assert.Contains(blocs, b => (b.Of, b.Commande, b.CleCommande, b.LigneDemande) == (90011, 90011, "9", 1));
        Assert.Contains(mouvements, m => (m.Commande, m.Ligne, m.NumeroAppel) == (90011, 2, "APP-T1"));
        Assert.Contains(mouvements, m => m.Commande == 0 && m.Of == 90011 && m.Quantite == 100);

        var liens = await Donnees.LiensAsync(BaseDeTest.Societe, 9999001, default);
        Assert.Contains(liens, x => (x.Commande, x.Cle, x.Ligne, x.LigneDemande) == (90001, "9", 2, 1));
        // Calendrier : le vendredi 27/11/2026 est suivi du lundi 30/11 ; options de l'article
        Assert.Equal(new DateOnly(2026, 11, 30), await Donnees.ProchainJourTravailleAsync(BaseDeTest.Societe, new DateOnly(2026, 11, 27), default));
        Assert.False(await Donnees.TraitementManuelAsync(BaseDeTest.Societe, "TSTAOT1", "", default));
        // Affectations LATYPE = 'S' des articles d'essai TSTAOT2 (lot 90002X affecté à la commande 90012/9)
        var affectations = await Donnees.AffectationsAsync(BaseDeTest.Societe, "TSTAOT2", "", surplus, default);
        sortie.WriteLine(string.Join("\n", affectations));
        var a = Assert.Single(affectations, x => (x.Of, x.CleOf, x.Commande, x.CleCommande) == (90002, "X", 90012, "9"));
        Assert.Equal(10, a.Quantite);
        Assert.Equal(10, a.LotSurplus + a.LotNormal);
        // Lot 90003X : 3 sur le dépôt surplus, 7 sur les autres
        var a3 = Assert.Single(await Donnees.AffectationsAsync(BaseDeTest.Societe, "TSTAOT3", "", surplus, default));
        Assert.Equal((3L, 7L), (a3.LotSurplus, a3.LotNormal));
        // Autre client : aucun bloc
        Assert.Empty((await Donnees.LireBlocsAsync(BaseDeTest.Societe, 411100, 376, "TSTAOT1", "", depots, surplus, default)).Blocs);
    }
}

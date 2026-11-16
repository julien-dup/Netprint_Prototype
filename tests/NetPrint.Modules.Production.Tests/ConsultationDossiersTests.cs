using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;
using NSubstitute;

namespace NetPrint.Modules.Production.Tests;

// Lot P1 : liste des dossiers de fabrication (types 1 et 2), chapitres de DOS005, règles du service. Sans base.
public sealed class ConsultationDossiersTests
{
    private static RequeteListeDossiers.Requete Requete(CriteresDossiers c) => RequeteListeDossiers.Construire("NP11F", 9, c);

    private static int NbParametres(string sql) => sql.Count(ch => ch == '?');

    [Fact]
    public void Par_defaut_les_types_1_et_2_non_soldes_les_plus_recents_d_abord()
    {
        var r = Requete(new CriteresDossiers());
        Assert.Contains("a.CCTYPC IN ('1', '2')", r.Sql);
        Assert.Contains("a.CCTAGS = ' '", r.Sql);
        Assert.Contains("ORDER BY a.RDOSS DESC, a.CCDCLE", r.Sql);
        Assert.Contains($"FETCH FIRST {LimitesRecherche.Maximum + 1} ROWS ONLY", r.Sql);
        Assert.Equal([9], r.Parametres);
        Assert.DoesNotContain("CCTYPC IN ('3'", r.Sql);
    }

    [Theory]
    [InlineData(FiltreTypeDossier.Of, "a.CCTYPC = '2'")]
    [InlineData(FiltreTypeDossier.CommandesSimples, "a.CCTYPC = '1'")]
    public void Filtre_sur_le_type(FiltreTypeDossier type, string condition) =>
        Assert.Contains(condition, Requete(new CriteresDossiers { Type = type }).Sql);

    [Fact]
    public void Avec_les_soldes_le_tag_n_est_plus_filtre() =>
        Assert.DoesNotContain("CCTAGS", Requete(new CriteresDossiers { AvecSoldes = true }).Sql.Split("FROM")[^1]);

    [Fact]
    public void Tous_les_criteres_sont_parametres_dans_l_ordre_des_points_d_interrogation()
    {
        var c = ConsultationDossiersService.Normaliser(new CriteresDossiers
        {
            Numero = 96334, Cle = "4", CompteGeneral = 411002, CompteClient = 87, Representant = 108, Devis = 43916, Modele = 12,
            Commande = 96334, Article = "6747*", ReferenceCommande = "ab_c", ReferenceImprime = "R%1", Designation = "dior  etiq",
            Fabricant = "cm", Du = new DateOnly(2025, 1, 1), Au = new DateOnly(2025, 12, 31),
            LivraisonDu = new DateOnly(2025, 2, 1), LivraisonAu = new DateOnly(2025, 3, 1),
        });
        var r = Requete(c);
        Assert.Equal(NbParametres(r.Sql), r.Parametres.Count);
        Assert.Equal<object?>(
            [9, 96334, "4", 411002, 87, 108, 43916, 12, 96334, "6747%", "AB\\_C%", "R\\%1%", "R\\%1%", "CM",
             "%DIOR%", "%DIOR%", "%ETIQ%", "%ETIQ%", 2025, 20250101, 2025, 20251231, 2025, 20250201, 2025, 20250301],
            r.Parametres);
        Assert.Contains("l.LADOSC = ?", r.Sql);
        Assert.Contains("l.LAART LIKE ?", r.Sql);
        Assert.Contains("UPPER(s.ARFIMP) LIKE ?", r.Sql);
    }

    [Fact]
    public void Le_compte_general_seul_filtre_tous_les_clients_du_compte()
    {
        var r = Requete(new CriteresDossiers { CompteGeneral = 411002 });
        Assert.Contains("a.RGEN = ?", r.Sql);
        Assert.DoesNotContain("a.RCLI = ?", r.Sql);
        Assert.Equal([9, 411002], r.Parametres);
    }

    [Theory]
    [InlineData("ABC", "l.LAART = ?", "ABC")]
    [InlineData("ABC*", "l.LAART LIKE ?", "ABC%")]
    [InlineData("*ABC", "TRIM(l.LAART) LIKE ?", "%ABC")]
    [InlineData("*ABC*", "l.LAART LIKE ?", "%ABC%")]
    public void Jokers_de_l_article(string saisie, string condition, string valeur)
    {
        var (c, v) = RequeteListeDossiers.Joker("l.LAART", saisie);
        Assert.StartsWith(condition, c);
        Assert.Equal(valeur, v);
    }

    [Theory]
    [InlineData("963348", 96334, "8")]
    [InlineData("00012A", 12, "A")]
    [InlineData("", null, null)]
    [InlineData("00000 ", null, null)]
    public void Commande_servie_lue_du_n_et_de_la_cle(string valeur, int? numero, string? cle)
    {
        var c = ConsultationDossiersDb2.CommandeDuLot(valeur);
        Assert.Equal(numero, c?.Numero);
        Assert.Equal(cle, c?.Cle);
    }

    [Fact]
    public void Chapitres_de_DOS005_dans_l_ordre_sans_les_chapitres_hors_perimetre()
    {
        // Paramétrage de la société 9 lu sur NP11F le 13/11
        var chapitres = ConsultationDossiersDb2.Chapitres([
            ("DOS500", "En-tête"), ("EXP040", "Plan de livraison"), ("DOS520", "Descriptif élément"), ("DOS530", "Matières"),
            ("DOS540", "Sous-traitances"), ("DOS570", "Données fabrication"), ("DOS560", "Texte technique"), ("DOS550", "Facturation"),
            ("DOS590", "Charge machine"), ("DOS595", "Bon à tirer"), ("ARC100", "Saisie ARC"), ("DOS596", "Saisie texte libre"),
            ("DOSDIR", "Gamme planning"), ("", "Gamme opératoire"), ("DOS591", "Articles a fabriquer")]);
        Assert.Equal(["DOS500", "EXP040", "DOS520", "DOS530", "DOS540", "DOS570", "DOS560", "DOS550", "DOS595", "ARC100", "DOS596", "GAMME", "DOS591"],
            chapitres.Select(c => c.Code));
        Assert.Equal("Gamme opératoire", chapitres.Single(c => c.Code == "GAMME").Libelle);
    }

    [Fact]
    public void Chapitres_vides_ou_en_double_ignores_en_tete_toujours_presente()
    {
        var chapitres = ConsultationDossiersDb2.Chapitres([("DOS530", "matières"), ("", ""), ("DOS530", "Matières"), ("DOS597", "Cortège")]);
        Assert.Equal(["DOS500", "DOS530"], chapitres.Select(c => c.Code));
        Assert.Equal("Matières", chapitres[1].Libelle);
    }

    [Fact]
    public void En_cours_d_un_article_lance_moins_fabrique_zero_s_il_est_solde()
    {
        ArticleAFabriquer Article(long lance, decimal fabrique, bool solde) =>
            new(1, "A", "", "", "", lance, fabrique, 0, null, solde, false, 0, null);
        Assert.Equal(400m, Article(1000, 600, false).EnCours);
        Assert.Equal(0m, Article(1000, 600, true).EnCours);
        Assert.Equal(0m, Article(1000, 1200, false).EnCours);
    }

    [Theory]
    [InlineData("4", "production/dossiers/96334/4")]
    [InlineData(" ", "production/dossiers/96334/_")]
    [InlineData("", "production/dossiers/96334/_")]
    public void Adresse_de_la_fiche_cle_a_blanc_ecrite_tiret_bas(string cle, string url) =>
        Assert.Equal(url, NetPrint.Modules.Production.Contrats.UrlsProduction.Dossier(96334, cle));

    // ---------- Service : contrôles et représentant imposé ----------
    private readonly ITiers tiers = Substitute.For<ITiers>();
    private readonly IUtilisateurCourant utilisateur = Substitute.For<IUtilisateurCourant>();

    private ConsultationDossiersService Service()
    {
        utilisateur.ExigerAsync().Returns(new UtilisateurConnecte("DLP", 9, "Essai", 411100));
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        return new ConsultationDossiersService(new ConsultationDossiersDb2(config), new ChapitresDossierDb2(config), tiers, utilisateur);
    }

    [Fact]
    public async Task Periode_inversee_refusee()
    {
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() =>
            Service().RechercherAsync(new CriteresDossiers { Du = new DateOnly(2025, 2, 1), Au = new DateOnly(2025, 1, 1) }));
        Assert.Contains("date de début", ex.Message);
    }

    [Fact]
    public async Task Client_sans_compte_general_refuse() =>
        await Assert.ThrowsAsync<RegleMetierException>(() => Service().RechercherAsync(new CriteresDossiers { CompteClient = 87 }));

    [Fact]
    public async Task Numero_nul_pas_de_fiche() => Assert.Null(await Service().LireAsync(0, "A"));

    // ---------- Chapitres : mise en forme des valeurs ----------
    [Fact]
    public void Valeurs_nulles_affichees_vides_et_nombres_a_la_francaise()
    {
        Assert.Equal("", ChapitresDossierDb2.Entier(0));
        Assert.Equal("12 500", ChapitresDossierDb2.Entier(12500).Replace(' ', ' '));
        Assert.Equal("2,5", ChapitresDossierDb2.Nombre(2.5m));
        Assert.Equal("", ChapitresDossierDb2.Format(0, 0));
        Assert.Equal("320 × 450,5", ChapitresDossierDb2.Format(320, 450.5m));
    }

    [Fact]
    public void Poses_par_planche_sans_les_planches_vides()
    {
        var poses = new decimal[15];
        (poses[0], poses[2]) = (2, 1);
        Assert.Equal("1:2 · 3:1", ChapitresDossierDb2.Poses(poses));
        Assert.Equal("", ChapitresDossierDb2.Poses(new decimal[15]));
    }

    [Theory]
    [InlineData("EXP040", true)]
    [InlineData("DOS520", true)]
    [InlineData("GAMME", true)]
    [InlineData("DOS500", false)]
    [InlineData("DOS591", false)]
    [InlineData("DOS590", false)]
    public void Chapitres_repris(string code, bool lisible) => Assert.Equal(lisible, ChapitresDossierDb2.EstLisible(code));

    // Chaque requête de chapitre reçoit exactement société, n°, clé
    [Theory]
    [InlineData("EXP040")] [InlineData("DOS520")] [InlineData("DOS530")] [InlineData("DOS540")] [InlineData("DOS570")]
    [InlineData("DOS560")] [InlineData("DOS550")] [InlineData("DOS595")] [InlineData("ARC100")] [InlineData("DOS596")]
    [InlineData("DOSREP")] [InlineData("DOSMAQ")] [InlineData("DOSAFC")] [InlineData("GAMME")]
    public void Trois_parametres_par_requete_de_chapitre(string code) =>
        Assert.All(ChapitresDossierDb2.NombresDeParametres(code), n => Assert.Equal(3, n));
}

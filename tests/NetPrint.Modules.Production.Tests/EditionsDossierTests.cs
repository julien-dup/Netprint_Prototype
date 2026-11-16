using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Impressions;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P6e : éditions du dossier, articles à fabriquer (DOS514P) et répartition (DOSREPP)
public sealed class EditionsDossierTests
{
    private static readonly EnteteEditionOf Entete = new(24722, "X", 411, 20, "SARL Client", "Étuis", "", "", null, new DateTime(2026, 11, 14, 10, 0, 0));

    private static LigneArticleLue Ligne(string article, long quantite, params LivraisonEditee[] livraisons) => new(article, "", quantite, "",
        "", null, "", $"Désignation {article}", "", "", 0, false, "C", 500, 40, 0, "", "", "", "", "", [], [], ["Obs article"], "", [], livraisons);

    private static ZonesFabricationLues Zones(string sens, bool sensAReprendre, params (int Zone, string Valeur, bool AReprendre)[] zones)
    {
        var valeurs = Enumerable.Repeat("", NatureEdition.Zones).ToArray();
        var reprendre = Enumerable.Repeat(true, NatureEdition.Zones).ToArray();
        foreach (var (z, v, r) in zones) (valeurs[z], reprendre[z]) = (v, r);
        return new ZonesFabricationLues(valeurs, reprendre, sens, sensAReprendre);
    }

    [Fact]
    public void Conditionnement_et_palette()
    {
        Assert.Equal("Carton(s) de 500 ex (40 par palette)", EditionsDossierService.Conditionnement("C", 500, 40));
        Assert.Equal("(12 par palette)", EditionsDossierService.Conditionnement("C", 0, 12));
        Assert.Equal($"{DocumentsPdf.Quantite(1_000)} ex", EditionsDossierService.Conditionnement("?", 1_000, 0));   // type inconnu : pas de « de »
        Assert.True(CodeBarres.EstCodable39("674853A1"));
        Assert.False(CodeBarres.EstCodable39("ART_1*"));                            // l'édition se fait sans code-barres
        Assert.Equal("", EditionsDossierService.Conditionnement("", 0, 0));
    }

    // BalisesSup : zones affichées par la nature ; valeur de l'OF (F7RA = N) remplacée par celle de l'article (A7RP = N)
    [Fact]
    public void Donnees_de_fabrication_de_l_OF_puis_de_l_article()
    {
        var libelles = Enumerable.Range(1, NatureEdition.Zones).Select(i => $"Zone{i}").ToArray();
        var affichees = Enumerable.Range(0, NatureEdition.Zones).Select(i => i is 0 or 1 or 2).ToArray();
        var nature = new NatureEdition(libelles, affichees, true);
        var of = Zones("3", false, (0, "OF-A", false), (1, "OF-B", false), (5, "cachée", false));
        var article = Zones("5", true, (1, "ART-B", false), (2, "ART-C", true));

        var (donnees, sens) = EditionsDossierService.DonneesFabrication(nature, of, article);

        Assert.Equal(["Zone1 OF-A", "Zone2 ART-B"], donnees);
        Assert.Equal("3", sens);                                                     // article « à reprendre » : sens de l'OF gardé
        var sansNature = EditionsDossierService.DonneesFabrication(null, of, article);        // catégorie sans TTPRED = 1
        Assert.Empty(sansNature.Donnees);
        Assert.Null(sansNature.Sens);
        Assert.Null(EditionsDossierService.DonneesFabrication(nature with { SensEnroulement = false }, of, article).Sens);
    }

    [Fact]
    public void Articles_regroupes_avec_total_et_livraisons()
    {
        var lu = new ArticlesEditionLus(Entete, false, true, null,
            [
                Ligne("A1", 1_000, new LivraisonEditee(new DateOnly(2026, 12, 1), false, 600, 0, "", "Client", "76000 Rouen"),
                    new LivraisonEditee(null, true, 400, 450, "AP1", "Client", "")),
                Ligne("A1", 500) with { Fers = [new FerEdite(true, "E00038", "Fer logo"), new FerEdite(false, "E00049", "")] },
                Ligne("B2", 300) with { ObservationsBagDossier = ["Obs dossier"] },
            ],
            new Dictionary<(string, string), ZonesFabricationLues>(), new Dictionary<(string, string), ZonesFabricationLues>(),
            new Dictionary<string, string>());

        var m = EditionsDossierService.Construire(lu);

        Assert.Equal(["A1", "B2"], m.Articles.Select(a => a.Article));
        var a1 = m.Articles[0];
        Assert.True(a1.AvecTotal);
        Assert.Equal(1_500, a1.TotalLance);
        Assert.Equal(1_000, a1.Lignes[0].TotalCommande);
        Assert.Null(a1.Lignes[1].TotalCommande);
        Assert.Equal("Carton(s) de 500 ex (40 par palette)", a1.Conditionnement);
        Assert.Equal(["Obs article"], a1.ObservationsBag);
        Assert.False(m.Articles[1].AvecTotal);
        Assert.Equal(["Obs dossier"], m.Articles[1].ObservationsBag);           // le cycle BAG du dossier passe avant l'article
        Assert.Equal(2, a1.Lignes[1].Fers.Count);                                  // outillage de la fiche de composition
        Assert.Null(a1.Lignes[0].LimiteP1);                                        // LIMITE P1 : seulement avec une commande servie
        Assert.Equal(700, EditionsDossierService.Construire(lu with
        {
            Lignes = [Ligne("C3", 900) with { Commande = "00012/8", QuantiteAffectee = 700 }],
        }).Articles[0].Lignes[0].LimiteP1);
        Assert.Null(EditionsDossierService.Construire(lu with
        {
            LimiteP1 = false, Lignes = [Ligne("C3", 900) with { Commande = "00012/8", QuantiteAffectee = 700 }],
        }).Articles[0].Lignes[0].LimiteP1);

        var pdf = DocumentsPdf.Generer("a.pdf", new DocumentArticlesAFabriquer(m with { UneParPage = true }));
        Assert.True(pdf.Contenu.Length > 1_000);
    }

    [Fact]
    public void Repartition_triee_par_poses_avec_caisses_et_vides()
    {
        var s = new SaisieRepartition { Etude = 12 };
        s.Planches[0] = new PlancheRepartition { Poses = 5, Code = "1", Forme = 10987 };
        s.Planches[1] = new PlancheRepartition { Poses = 2, Code = "2", Forme = RepartitionDossierService.SansForme };
        var a = new LigneRepartition { Ligne = 1, Article = "A", Quantite = 1_001, EmballagePar = 500, MatiereUc = 77 };
        a.Poses[0] = 1;
        a.Poses[1] = 2;
        var c = new LigneRepartition { Ligne = 2, Article = "C", Quantite = 3_000, MatiereUc = RepartitionDossierService.SansForme };
        c.Poses[0] = 3;
        s.Lignes.AddRange([a, c]);

        var m = EditionsDossierService.Construire(s, new ComplementRepartition(Entete, "Étude 12", new Dictionary<int, string> { [77] = "Carton" }, true,
            [new DorureEditee(1, 120, 5, "Or", 2, 300, 10, EditionsDossierService.Bobines(300, 120, 122))]));

        Assert.Equal(2, m.NombrePlanches);
        Assert.Equal(["C", "A"], m.Lignes.Select(l => l.Article));                // 3 poses avant 1 sur la planche 1
        Assert.Equal(3, m.Lignes[1].Caisses);                                       // 1 001 / 500 arrondi au-dessus
        Assert.Equal("Carton (77)", m.Lignes[1].Matiere);
        Assert.Equal("", m.Lignes[0].Matiere);
        Assert.Equal(1, m.Vides![0]);                                               // 5 poses, 4 occupées
        Assert.Equal(4_001, m.TotalQuantite);
        var uc = Assert.Single(m.Conditionnements);                               // C n'a pas d'emballage
        Assert.Equal((3L, 77, "Carton", 500), (uc.Caisses, uc.Matiere, uc.LibelleMatiere, uc.Par));
        Assert.Equal(21, m.Dorures[0].Bobines);                                     // 300 m² / 0,12 m = 2 500 m, / 122 m = 20,5 → 21
        Assert.Equal(0, EditionsDossierService.Bobines(300, 0, 122));

        var sansEtude = EditionsDossierService.Construire(new SaisieRepartition { Lignes = { a } }, new ComplementRepartition(Entete, "", new Dictionary<int, string>()));
        Assert.Null(sansEtude.Vides);
        Assert.Empty(sansEtude.Conditionnements);                                 // PIGNOR = O : pas de conditionnement
        Assert.True(DocumentsPdf.Generer("r.pdf", new DocumentRepartition(m)).Contenu.Length > 1_000);
    }

    // OF récents de la société 9 (données de fabrication, livraisons) et répartition de la société 11 : PDF dans le dossier temporaire
    [FactDb2]
    public async Task Editions_d_OF_reels()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        async Task<(int, string)> Dossier(string sql)
        {
            await using var rd = await Db2Production.Lire(cnx, null, sql, default);
            Assert.True(await rd.ReadAsync());
            return (rd.Entier(0), rd.Texte(1));
        }
        var (numero, cle) = await Dossier($"""
            SELECT a.RDOSS, a.CCDCLE FROM {b}.AB001 a
            WHERE a.RSOC = 9 AND a.CCTYPC = '2' AND EXISTS (SELECT 1 FROM {b}.AB0072 z WHERE z.RSOC = a.RSOC AND z.RDOSS = a.RDOSS AND z.F7DCLE = a.CCDCLE)
              AND EXISTS (SELECT 1 FROM {b}.AB0020 l WHERE l.RSOC = a.RSOC AND l.RDOSS = a.RDOSS AND l.LADCLE = a.CCDCLE AND l.LADOSC <> 0)
            ORDER BY a.RDOSS DESC FETCH FIRST 1 ROW ONLY
            """);
        var lu = await new EditionsDossierDb2(BaseDeTest.Configuration).ArticlesAsync(9, numero, cle, null, default);
        Assert.NotNull(lu);
        var m = EditionsDossierService.Construire(lu);
        Assert.NotEmpty(m.Articles);
        Assert.Contains(m.Articles, a => a.Lignes.Any(l => l.Commande != ""));
        var pdf = DocumentsPdf.Generer("a.pdf", new DocumentArticlesAFabriquer(m));
        await File.WriteAllBytesAsync(Path.Combine(Path.GetTempPath(), $"DOS514-{numero}.pdf"), pdf.Contenu);

        // Outillage : dossier de la société 8 avec des fers à dorer sur sa fiche de composition
        (numero, cle) = await Dossier($"""
            SELECT f.FCDOSS, f.FCDCLE FROM {b}.AFC020 f WHERE f.RSOC = 8 AND f.FCFAD1 <> ' '
              AND EXISTS (SELECT 1 FROM {b}.AB0020 l JOIN {b}.SPF010 s ON s.RSOC = l.RSOC AND s.AARTIC = l.LAART AND s.AINDIC = l.LAIND
                          WHERE l.RSOC = f.RSOC AND l.RDOSS = f.FCDOSS AND l.LADCLE = f.FCDCLE AND l.LALIG = f.LALIG AND s.ANFICO = f.RNFICO)
            ORDER BY f.FCDOSS DESC FETCH FIRST 1 ROW ONLY
            """);
        var fers = EditionsDossierService.Construire((await new EditionsDossierDb2(BaseDeTest.Configuration).ArticlesAsync(8, numero, cle, null, default))!);
        Assert.Contains(fers.Articles.SelectMany(a => a.Lignes), l => l.Fers.Any(f => f.Dorer));
        await File.WriteAllBytesAsync(Path.Combine(Path.GetTempPath(), $"DOS514-fers-{numero}.pdf"),
            DocumentsPdf.Generer("f.pdf", new DocumentArticlesAFabriquer(fers)).Contenu);

        (numero, cle) = await Dossier($"""
            SELECT e.RDOSS, e.LADCLE FROM {b}.ABREPE e JOIN {b}.AB001 a ON a.RSOC = e.RSOC AND a.RDOSS = e.RDOSS AND a.CCDCLE = e.LADCLE
            WHERE e.RSOC = 11 AND e.LRPOS2 <> 0 ORDER BY e.RDOSS DESC FETCH FIRST 1 ROW ONLY
            """);
        var rep = await new RepartitionDossierDb2(BaseDeTest.Configuration).LireAsync(11, numero, cle, null, default);
        Assert.NotNull(rep);
        var complement = await new EditionsDossierDb2(BaseDeTest.Configuration)
            .ComplementRepartitionAsync(11, numero, cle, null, rep.Saisie.Etude, rep.Saisie.Lignes.Select(l => l.MatiereUc), default);
        var r = EditionsDossierService.Construire(rep.Saisie, complement!);
        Assert.True(r.NombrePlanches >= 2);
        pdf = DocumentsPdf.Generer("r.pdf", new DocumentRepartition(r));
        await File.WriteAllBytesAsync(Path.Combine(Path.GetTempPath(), $"DOSREPP-{numero}.pdf"), pdf.Contenu);
    }
}

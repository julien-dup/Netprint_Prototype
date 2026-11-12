using ClosedXML.Excel;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services.Import;
using NetPrint.Socle;
using M = NetPrint.Modules.Ventes.Services.Import.MoteurImportCommande;

namespace NetPrint.Modules.Ventes.Tests.Commandes;

// Import de lignes de commande depuis un fichier Excel (reprise du WinDev ImportCommande) : lecture du classeur, modèles
// du .ini, génération des lignes dans les modes D, A, 2, E et en planches de sous-références, anomalies
public class ImportCommandeTests
{
    private static readonly DateOnly Aujourdhui = new(2026, 11, 11);

    // ---------- Lecture du fichier ----------
    [Fact]
    public void Lit_un_classeur_xlsx_avec_nombres_dates_et_textes()
    {
        var f = Feuille(
            ["Article", "Quantité", "Date", "Prix"],
            ["ABC 12", 1500, new DateTime(2026, 11, 20), 92.5],
            [12345, "2 000", "25/11/2026", "92,50"],
            [null, null, 20261201, null]);

        Assert.Equal(4, f.NombreLignes);
        Assert.Equal("ABC 12", f.Texte(2, 1));
        Assert.Equal("12345", f.Texte(3, 1));                       // code numérique lu sans décimales
        Assert.True(f.Nombre(3, 2, out var q) && q == 2000);        // espace des milliers
        Assert.True(f.Nombre(3, 4, out var p) && p == 92.5m);       // virgule décimale
        Assert.True(f.Date(2, 3, out var d1) && d1 == new DateOnly(2026, 11, 20));
        Assert.True(f.Date(3, 3, out var d2) && d2 == new DateOnly(2026, 11, 25));
        Assert.True(f.Date(4, 3, out var d3) && d3 == new DateOnly(2026, 12, 1));   // AAAAMMJJ
        Assert.False(f.Nombre(2, 1, out _));                         // « ABC 12 » n'est pas un nombre
        Assert.True(f.Vide(4, 1));
    }

    [Fact]
    public void Lit_un_fichier_csv_et_refuse_un_autre_format()
    {
        var csv = System.Text.Encoding.UTF8.GetBytes("Article;Quantité\nA001;1200\n");
        var f = FeuilleImport.Lire("commande.csv", csv);
        Assert.Equal("A001", f.Texte(2, 1));
        Assert.True(f.Nombre(2, 2, out var q) && q == 1200);
        Assert.Throws<RegleMetierException>(() => FeuilleImport.Lire("commande.pdf", csv));
        Assert.Throws<RegleMetierException>(() => FeuilleImport.Lire("commande.xlsx", [1, 2, 3]));
    }

    [Theory]
    [InlineData(1, "A")]
    [InlineData(26, "Z")]
    [InlineData(27, "AA")]
    [InlineData(45, "AS")]
    public void Lettres_de_colonnes(int colonne, string lettre)
    {
        Assert.Equal(lettre, FeuilleImport.Lettre(colonne));
        Assert.Equal(colonne, FeuilleImport.Colonne(lettre));
        Assert.Equal(colonne, FeuilleImport.Colonne(colonne.ToString()));
        Assert.Equal(colonne, FeuilleImport.Colonne(lettre.ToLowerInvariant()));
    }

    // ---------- Modèles ----------
    [Fact]
    public void Reprend_les_modeles_d_un_ImportCde_ini()
    {
        var modeles = ModelesImportRegles.LireIni(Ini);
        Assert.Equal(["OXADIS 1", "cde sans ss ref 1"], modeles.Select(m => m.Nom));

        var planches = modeles[0];
        Assert.Equal(TypeImport.Planches, planches.Type);
        Assert.False(planches.ReferenceImprimee);
        Assert.Equal((2, 4, 16, 45, 1, 2), (planches.LigneTitres, planches.PremiereLigne, planches.PlancheColonneDe, planches.PlancheColonneA,
            planches.PlancheLigneAppel, planches.PlancheLigneQuantite));
        Assert.Equal((4, 12, 1, 7, 8, 9, 10, 13, 3), (planches.Colonnes.Article, planches.Colonnes.Quantite, planches.Colonnes.DateLivraison,
            planches.Colonnes.CodeSousReference, planches.Colonnes.NumeroPose, planches.Colonnes.Marque, planches.Colonnes.DesignationSousReference,
            planches.Colonnes.DesignationDossier, planches.Colonnes.RefDossierHorticole));
        Assert.True(planches.UniteArticle);
        Assert.False(planches.PrixArticle);

        var detail = modeles[1];
        Assert.Equal((TypeImport.Detail, GenerationLignes.ALaDemandeEtAppels, true), (detail.Type, detail.Generation, detail.ReferenceImprimee));
        Assert.Equal((3, 4, 6, 5, 8, 9), (detail.Colonnes.Article, detail.Colonnes.Designation, detail.Colonnes.Quantite, detail.Colonnes.Prix,
            detail.Colonnes.NumeroAppel, detail.Colonnes.DateLivraison));
        Assert.Empty(ModelesImportRegles.Controler(planches));
        Assert.Empty(ModelesImportRegles.Controler(detail));
    }

    [Fact]
    public void Colonnes_du_modele_ecrites_et_relues_en_base()
    {
        var c = new ColonnesImport { Article = 4, Quantite = 12, DateLivraison = 1, CodeSousReference = 7, RefProduitClientFinal = 5 };
        var texte = ModelesImportRegles.EcrireColonnes(c);
        Assert.Equal("Article=4;Quantite=12;DateLivraison=1;CodeSousReference=7;RefProduitClientFinal=5", texte);
        Assert.Equal(c, ModelesImportRegles.LireColonnes(texte));
    }

    [Fact]
    public void Modele_incomplet_refuse()
    {
        var m = ModeleDetail(GenerationLignes.Appels) with { Colonnes = new ColonnesImport { Article = 1 } };
        var erreurs = ModelesImportRegles.Controler(m);
        Assert.Contains("La colonne de la date de livraison doit être renseignée.", erreurs);
        Assert.Contains("La colonne de la quantité doit être renseignée.", erreurs);
        Assert.Contains("La colonne du n° d'appel doit être renseignée.", erreurs);

        var e = ModeleDetail(GenerationLignes.AppelsSurExistantes) with { Colonnes = ModeleDetail(GenerationLignes.Appels).Colonnes with { NumeroAdresse = 0 } };
        Assert.Contains("La colonne du n° d'adresse de livraison doit être renseignée.", ModelesImportRegles.Controler(e));

        var r = Generer(Feuille(["x"]), ModeleDetail(GenerationLignes.Appels) with { PremiereLigne = 0 });
        Assert.Contains(r.Anomalies, a => a.Bloquante && a.Message.Contains("première ligne"));
        Assert.Empty(r.Lignes);
    }

    // ---------- Mode 2 : ligne « à la demande » soldée et un appel par ligne ----------
    [Fact]
    public void Mode_2_regroupe_les_lignes_consecutives_d_un_article()
    {
        var f = Feuille(
            ["Commande"], [], ["", "", "Réf.", "Désignation", "Prix", "Qté", "", "Appel", "Date"],
            [null, null, "REF-A", "Étiquette A", 92, 1000, null, "APP1", new DateTime(2026, 11, 20)],
            [null, null, "REF-A", "", 92.5, 2000, null, "APP2", new DateTime(2026, 11, 25)],
            [],
            [null, null, "REF-B", "", 50, 500, null, "APP3", new DateTime(2026, 12, 1)]);
        var r = Generer(f, ModeleDetail(GenerationLignes.ALaDemandeEtAppels));

        Assert.DoesNotContain(r.Anomalies, a => a.Bloquante);
        Assert.Equal(5, r.Lignes.Count);
        var (origineA, appel1, appel2) = (r.Lignes[0], r.Lignes[1], r.Lignes[2]);
        Assert.Equal(StatutsLigne.ALaDemande, origineA.Ligne.Statut);
        Assert.Equal(3000, origineA.Ligne.Quantite);
        Assert.Equal(92.5m, origineA.Ligne.PrixBrut);                     // prix et date de la dernière ligne du groupe (R5)
        Assert.Equal(new DateOnly(2026, 11, 25), origineA.Ligne.DateLivraison);
        Assert.Equal("Étiquette A", origineA.Ligne.Designation);           // désignation de la première ligne
        Assert.Equal("A001", origineA.Ligne.Article);
        Assert.Equal("LM", origineA.Ligne.Unite);
        Assert.Equal(4, origineA.LigneFichier);

        Assert.Equal((StatutsLigne.Normal, 1, 1000, "APP1", new DateOnly(2026, 11, 20)),
            (appel1.Ligne.Statut, appel1.RangOrigine, appel1.Ligne.Quantite, appel1.Ligne.NumeroAppel, appel1.Ligne.DateLivraison));
        Assert.Equal((2000, "APP2", new DateOnly(2026, 11, 25), 92.5m), (appel2.Ligne.Quantite, appel2.Ligne.NumeroAppel, appel2.Ligne.DateLivraison, appel2.Ligne.PrixBrut));
        Assert.Equal(Aujourdhui, appel1.Ligne.DateAppel);
        Assert.Equal(92.5m * 2, appel2.Ligne.Montant);                    // 2 000 au prix du mille

        Assert.Equal(("B002", 500, StatutsLigne.ALaDemande), (r.Lignes[3].Ligne.Article, r.Lignes[3].Ligne.Quantite, r.Lignes[3].Ligne.Statut));
        Assert.Equal(4, r.Lignes[4].RangOrigine);
    }

    // ---------- Mode D : une ligne « à la demande » par article ----------
    [Fact]
    public void Mode_D_cumule_et_arrondit_au_conditionnement()
    {
        var f = FichierDetail(("REF-C", 1000, 10m, "", 20), ("REF-C", 1100, 11m, "", 21));
        var sansArrondi = Generer(f, ModeleDetail(GenerationLignes.ALaDemande));
        Assert.Contains(sansArrondi.Anomalies, a => a.Bloquante && a.Message.Contains("non fractionnable") && a.Message.Contains("500"));
        Assert.Empty(sansArrondi.Lignes);

        var r = Generer(f, ModeleDetail(GenerationLignes.ALaDemande), o => o with { Arrondi = true });
        var l = Assert.Single(r.Lignes);
        Assert.Equal((StatutsLigne.ALaDemande, 2500, 11m), (l.Ligne.Statut, l.Ligne.Quantite, l.Ligne.PrixBrut));   // 2 100 arrondi à 2 500
    }

    // ---------- Mode A : une ligne normale par ligne du fichier ----------
    [Fact]
    public void Mode_A_cree_une_ligne_normale_par_ligne_avec_ses_valeurs()
    {
        var f = FichierDetail(("REF-A", 1000, 90m, "APP1", 20), ("REF-A", 3000, 95m, "APP2", 24));
        var m = ModeleDetail(GenerationLignes.Appels) with
        {
            UniteArticle = true, DesignationArticle = true,
            Colonnes = ModeleDetail(GenerationLignes.Appels).Colonnes with { Texte1 = 7, PrixRevient = 2 },
        };
        var r = Generer(f, m, o => o with { Adresse = AdresseImport.Numero, NumeroAdresse = 4 });

        Assert.DoesNotContain(r.Anomalies, a => a.Bloquante);
        Assert.Equal(2, r.Lignes.Count);
        var (l1, l2) = (r.Lignes[0].Ligne, r.Lignes[1].Ligne);
        Assert.All(r.Lignes, g => Assert.Null(g.RangOrigine));
        Assert.Equal((StatutsLigne.Normal, 0, 1000, 90m, "APP1"), (l1.Statut, l1.LigneOrigine, l1.Quantite, l1.PrixBrut, l1.NumeroAppel));
        Assert.Equal((3000, 95m, new DateOnly(2026, 11, 24)), (l2.Quantite, l2.PrixBrut, l2.DateLivraison));
        Assert.Equal("UN", l1.Unite);                                       // unité de la fiche article (mode A)
        Assert.Equal("ETIQ A", l1.Designation);                             // désignation de la fiche article
        Assert.Equal(4, l1.NumeroAdresse);
        Assert.Equal(7.25m, l1.PrixCession);                                // prix de revient lu dans le fichier
        Assert.Equal("Texte APP1", l1.Texte);                               // texte commercial de la ligne
        Assert.Equal(90m * 1000, l1.Montant);                               // unité UN : diviseur 1
    }

    [Fact]
    public void Prix_de_la_fiche_article_et_prix_manquant()
    {
        var f = FichierDetail(("REF-A", 1000, null, "APP1", 20));
        var sansPrix = Generer(f, ModeleDetail(GenerationLignes.Appels));
        Assert.Contains(sansPrix.Anomalies, a => a.Bloquante && a.Ligne == 4 && a.Colonne == 5 && a.Message == "Le prix de vente doit être renseigné.");

        var r = Generer(f, ModeleDetail(GenerationLignes.Appels) with { PrixArticle = true });
        Assert.Equal(80m, Assert.Single(r.Lignes).Ligne.PrixBrut);
    }

    // ---------- Mode E : appels sur les lignes « à la demande » existantes ----------
    [Fact]
    public void Mode_E_appelle_la_ligne_a_la_demande_existante()
    {
        var f = Feuille(
            ["Article", "Qté", "Date", "Adresse", "Appel"],
            ["A001", 3000, new DateTime(2026, 11, 20), 1, "CDE-9"],
            ["A001", 4000, new DateTime(2026, 11, 27), 2, null],
            ["B002", 100, new DateTime(2026, 11, 27), 9, null]);
        var m = new ModeleImport
        {
            Nom = "E", Generation = GenerationLignes.AppelsSurExistantes, LigneTitres = 1, PremiereLigne = 2,
            Colonnes = new ColonnesImport { Article = 1, Quantite = 2, DateLivraison = 3, NumeroAdresse = 4, NumeroAppel = 5 },
        };
        var origine = new LigneSaisie
        {
            NumeroLigne = 3, Statut = StatutsLigne.ALaDemande, Article = "A001", CodeVente = "2", Designation = "CONTRAT A", Quantite = 5000,
            Unite = "LM", PrixBrut = 88, PrixNet = 88, NumeroAppel = "CONTRAT", LigneOrigine = 3, QuantiteOrigine = 9000, QuantiteLivree = 0,
        };
        var r = Generer(f, m, referentiel: Referentiel() with { LignesALaDemande = [new M.LigneALaDemande(3, origine)], LignesExistantes = 3, DerniereLigne = 3 });

        Assert.Contains(r.Anomalies, a => a.Bloquante && a.Ligne == 4 && a.Message.Contains("Aucune ligne « à la demande »"));
        Assert.Contains(r.Anomalies, a => !a.Bloquante && a.Message.Contains("dépasse le reste à appeler de la ligne 3"));
        Assert.DoesNotContain(r.Anomalies, a => a.Message.Contains("contient déjà"));   // E : la commande a forcément des lignes
        Assert.Equal(2, r.Lignes.Count);
        var (a1, a2) = (r.Lignes[0].Ligne, r.Lignes[1].Ligne);
        Assert.Equal((StatutsLigne.Normal, 3, 3000, 1, "CDE-9", 88m, "CONTRAT A"),
            (a1.Statut, a1.LigneOrigine, a1.Quantite, a1.NumeroAdresse, a1.NumeroAppel, a1.PrixBrut, a1.Designation));
        Assert.Equal(("CONTRAT", 0, 264m), (a2.NumeroAppel, a2.QuantiteOrigine, a1.Montant));   // n° d'appel de l'origine à défaut
        Assert.Null(r.Lignes[0].RangOrigine);
    }

    // ---------- Planches de sous-références (OXADIS) ----------
    [Fact]
    public void Planches_un_appel_par_planche_et_les_sous_references()
    {
        var m = ModelesImportRegles.LireIni(Ini)[0];
        var ligne1 = new object?[18];
        ligne1[15] = "72233"; ligne1[16] = "72234"; ligne1[17] = "72235";
        var ligne2 = new object?[18];
        ligne2[15] = 1000; ligne2[16] = 700; ligne2[17] = 500;
        object?[] Sous(string sref, int pose, string des, int qte, object? p1, object? p2, object? p3) =>
            [new DateTime(2026, 12, 4), 92, "20170730", "353 - 1311", "J278A", "353J278", sref, pose, "JARDIBES", des, null, qte,
             "CDE DEC 2017", "1311", null, p1, p2, p3];
        var f = Feuille(ligne1, ligne2, [], Sous("353J278A", 278, "AURUM", 2000, 2, 0, 1), Sous("353J252A", 252, "ARUM BLANC", 4000, 4, 3, null));

        var r = Generer(f, m);

        Assert.DoesNotContain(r.Anomalies, a => a.Bloquante);
        Assert.Equal(4, r.Lignes.Count);
        var origine = r.Lignes[0];
        Assert.Equal((StatutsLigne.ALaDemande, "353 - 1311", 6000, 92m, "ETIQ PLANCHE"),
            (origine.Ligne.Statut, origine.Ligne.Article, origine.Ligne.Quantite, origine.Ligne.PrixBrut, origine.Ligne.Designation));
        Assert.Equal(new DateOnly(2026, 12, 4), origine.Ligne.DateLivraison);

        var p1 = r.Lignes[1];
        Assert.Equal((1, 6000, "72233"), (p1.RangOrigine, p1.Ligne.Quantite, p1.Ligne.NumeroAppel));   // (2 + 4) poses × 1 000
        Assert.Equal(2, p1.SousReferences.Count);
        var s = p1.SousReferences[0];
        Assert.Equal((278, "353J278A", "JARDIBES", 2000, 2, "AURUM", "CDE DEC 2017"), (s.NumeroPose, s.Code, s.Marque, s.Quantite, s.NombrePoses, s.Designation, s.DesignationDossier));
        Assert.Equal(("20170730", "353J278", "1311", "20170730", "J278A"), (s.RefCommande, s.CodeEmballage, s.CodeClient, s.RefDossier, s.RefProduit));

        Assert.Equal((2100, "72234"), (r.Lignes[2].Ligne.Quantite, r.Lignes[2].Ligne.NumeroAppel));   // 3 poses × 700
        Assert.Single(r.Lignes[2].SousReferences);
        Assert.Equal(500, r.Lignes[3].Ligne.Quantite);
        Assert.Equal("LM", r.Lignes[3].Ligne.Unite);
    }

    [Fact]
    public void Planche_sans_quantite_ignoree_et_sous_reference_sans_code_refusee()
    {
        var m = ModelesImportRegles.LireIni(Ini)[0];
        var ligne2 = new object?[17];
        ligne2[15] = 1000;   // planche P (colonne Q) sans quantité
        object?[] sous = [new DateTime(2026, 12, 4), 92, null, "353 - 1311", null, null, "", 1, null, "X", null, null, null, null, null, 1, 1];
        var r = Generer(Feuille([], ligne2, [], sous), m);
        Assert.Contains(r.Anomalies, a => a.Bloquante && a.Colonne == 7 && a.Message.Contains("code de la sous-référence"));

        sous[6] = "SREF";
        var r2 = Generer(Feuille([], ligne2, [], sous), m);
        Assert.Contains(r2.Anomalies, a => !a.Bloquante && a.Ligne == 2 && a.Colonne == 17 && a.Message.Contains("pas de quantité"));
        Assert.Equal(2, r2.Lignes.Count);
    }

    [Fact]
    public void Planche_quantite_invalide_ou_trop_grande_refusee()
    {
        var m = ModelesImportRegles.LireIni(Ini)[0];
        object?[] sous = [new DateTime(2026, 12, 4), 92, null, "353 - 1311", null, null, "SREF", 1, null, "X", null, null, null, null, null, 999, 1];
        var ligne2 = new object?[17];
        ligne2[15] = 2.5;           // planche P : quantité non entière
        ligne2[16] = 3_000_000.0;   // planche Q : 999 poses × 3 000 000 dépasse 8 chiffres
        sous[16] = 999;
        var r = Generer(Feuille([], ligne2, [], sous), m);
        Assert.Contains(r.Anomalies, a => a.Bloquante && a.Ligne == 2 && a.Colonne == 16 && a.Message == "Quantité de planche invalide (2,5).");
        Assert.Contains(r.Anomalies, a => a.Bloquante && a.Colonne == 17 && a.Message.Contains("trop grande"));
        Assert.Empty(r.Lignes);
    }

    [Fact]
    public void Ini_en_windows_1252_et_devis_saisi()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var octets = System.Text.Encoding.GetEncoding(1252).GetBytes("[Traitement1]\nNom=Modèle été\n");
        Assert.Equal("Modèle été", ModelesImportRegles.LireIni(ModelesImportRegles.DecoderIni(octets))[0].Nom);
        Assert.Equal("Modèle été", ModelesImportRegles.LireIni(ModelesImportRegles.DecoderIni(System.Text.Encoding.UTF8.GetBytes("[Traitement1]\nNom=Modèle été\n")))[0].Nom);

        Assert.True(ModelesImportRegles.LireDevis(" 12345 / 1 / 2 ", out var d) && d == new ReferenceDevis(12345, 1, 2));
        Assert.True(ModelesImportRegles.LireDevis("", out var vide) && vide is null);
        Assert.False(ModelesImportRegles.LireDevis("12345/1", out _));
        Assert.False(ModelesImportRegles.LireDevis("abc/1/1", out _));
    }

    // ---------- Anomalies ----------
    [Fact]
    public void Articles_inconnus_ambigus_ou_refuses()
    {
        var f = FichierDetail(("INCONNU", 1000, 10m, "A", 20), ("REF-DOUBLE", 1000, 10m, "B", 20), ("REF-CLOS", 1000, 10m, "C", 20),
            ("REF-UC", 1000, 10m, "D", 20));
        var r = Generer(f, ModeleDetail(GenerationLignes.Appels));
        Assert.Contains(r.Anomalies, a => a.Ligne == 4 && a.Colonne == 3 && a.Message == "Aucun article actif n'a la référence imprimée « INCONNU »." && a.Bloquante);
        // deux articles non remplacés, aucun au client : le plus grand code, avec avertissement
        Assert.Contains(r.Anomalies, a => a.Ligne == 5 && a.Message == M.ReferenceMultiple && !a.Bloquante);
        Assert.Contains(r.Anomalies, a => a.Ligne == 6 && a.Message.Contains("clôturé"));
        Assert.Contains(r.Anomalies, a => a.Ligne == 7 && a.Message.Contains("UC"));
        Assert.Equal("D2", Assert.Single(r.Lignes).Ligne.Article);
    }

    [Fact]
    public void Reference_portee_par_plusieurs_articles_dont_un_du_client()
    {
        var referentiel = Referentiel();
        var articles = new Dictionary<string, IReadOnlyList<M.ArticleImport>>(referentiel.Articles)
        {
            ["REF-DOUBLE"] = [Art("D1", "REF-DOUBLE", a => a with { CompteClient = 999 }), Art("D2", "REF-DOUBLE")],
        };
        var r = Generer(FichierDetail(("REF-DOUBLE", 1000, 10m, "A", 20)), ModeleDetail(GenerationLignes.Appels),
            referentiel: referentiel with { Articles = articles });
        Assert.Equal("D2", Assert.Single(r.Lignes).Ligne.Article);
    }

    // Cas VYNEX (société 11) : chaque campagne recrée les articles sous la même référence imprimée ; le WinDev a retenu
    // l'article actif le plus récent
    [Fact]
    public void Reference_portee_par_plusieurs_articles_du_client_le_plus_recent_non_remplace()
    {
        var referentiel = Referentiel();
        var articles = new Dictionary<string, IReadOnlyList<M.ArticleImport>>(referentiel.Articles)
        {
            ["178075_816724"] = [Art("029284", "178075_816724"), Art("031595", "178075_816724"),
                Art("032999", "178075_816724", a => a with { Remplacement = "O" })],
            ["178087_816725"] = [Art("031139", "178087_816725", a => a with { Remplacement = "O" }), Art("030945", "178087_816725")],
            // le non remplacé passe en priorité, même s'il n'est pas au client de la commande
            ["REF-AUTRE"] = [Art("R1", "REF-AUTRE", a => a with { Remplacement = "O" }), Art("R2", "REF-AUTRE", a => a with { CompteClient = 999 })],
            // codes non cadrés : 10000 est plus grand que 9999
            ["REF-LONG"] = [Art("9999", "REF-LONG"), Art("10000", "REF-LONG")],
            // à statut égal, l'article du client passe devant
            ["REF-CLIENT"] = [Art("100", "REF-CLIENT"), Art("200", "REF-CLIENT", a => a with { CompteClient = 999 })],
        };
        var r = Generer(FichierDetail(("178075_816724", 1000, 10m, "A", 20), ("178087_816725", 1000, 10m, "B", 20),
                ("REF-AUTRE", 1000, 10m, "C", 20), ("REF-LONG", 1000, 10m, "D", 20), ("REF-CLIENT", 1000, 10m, "E", 20)),
            ModeleDetail(GenerationLignes.Appels), referentiel: referentiel with { Articles = articles });

        Assert.Equal(["031595", "030945", "R2", "10000", "100"], r.Lignes.Select(l => l.Ligne.Article));
        Assert.Equal([4, 7], r.Anomalies.Where(a => a.Message == M.ReferenceMultiple && !a.Bloquante && a.Colonne == 3).Select(a => a.Ligne));
    }

    [Fact]
    public void Cellules_illisibles_et_controles_des_lignes()
    {
        var f = Feuille(["Réf", "Qté", "Date", "Prix", "Unité", "Appel"],
            ["REF-A", "beaucoup", new DateTime(2026, 11, 20), 10, null, "X"],
            ["REF-A", 1000, "demain", 10, null, "X"],
            ["REF-A", 1000, new DateTime(2026, 11, 2), 10, "ZZ", "X"]);
        var m = new ModeleImport
        {
            Nom = "A", Generation = GenerationLignes.Appels, ReferenceImprimee = true, LigneTitres = 1, PremiereLigne = 2,
            Colonnes = new ColonnesImport { Article = 1, Quantite = 2, DateLivraison = 3, Prix = 4, Unite = 5, NumeroAppel = 6 },
        };
        var r = Generer(f, m, referentiel: Referentiel() with { LignesExistantes = 2, DerniereLigne = 2 });
        Assert.Contains(r.Anomalies, a => a.Ligne == 2 && a.Colonne == 2 && a.Message == "Quantité illisible « beaucoup »." && a.Bloquante);
        Assert.Contains(r.Anomalies, a => a.Ligne == 3 && a.Colonne == 3 && a.Message == "Date illisible « demain »." && a.Bloquante);
        Assert.Contains(r.Anomalies, a => a.Ligne == 4 && a.Message == "L'unité de vente « ZZ » n'existe pas." && a.Bloquante);
        Assert.Contains(r.Anomalies, a => a.Ligne == 4 && a.Message == "Date de livraison passée (02/11/2026)." && !a.Bloquante);
        Assert.Contains(r.Anomalies, a => a.Ligne == 0 && a.Message.StartsWith("La commande contient déjà 2 ligne(s)") && !a.Bloquante);
        Assert.Single(r.Lignes);
    }

    [Fact]
    public void Plus_de_999_lignes_refuse_et_adresse_inexistante()
    {
        var f = FichierDetail(("REF-A", 1000, 10m, "A", 20), ("REF-A", 1000, 10m, "B", 20));
        var r = Generer(f, ModeleDetail(GenerationLignes.Appels), referentiel: Referentiel() with { DerniereLigne = 998, LignesExistantes = 998 });
        Assert.Contains(r.Anomalies, a => a.Bloquante && a.Message.Contains("dépasserait 999 lignes"));

        var r2 = Generer(f, ModeleDetail(GenerationLignes.Appels), o => o with { Adresse = AdresseImport.Numero, NumeroAdresse = 77 });
        Assert.Contains(r2.Anomalies, a => a.Bloquante && a.Ligne == 0 && a.Message == "L'adresse de livraison n° 77 n'existe pas pour ce client.");

        var siege = Generer(f, ModeleDetail(GenerationLignes.Appels), o => o with { Adresse = AdresseImport.Aucune });
        Assert.All(siege.Lignes, g => Assert.True(g.Ligne.AdresseSiege && g.Ligne.NumeroAdresse is null));
    }

    [Fact]
    public void Client_EDI_numero_d_appel_obligatoire()
    {
        var r = Generer(FichierDetail(("REF-A", 1000, 10m, "", 20)), ModeleDetail(GenerationLignes.Appels),
            referentiel: Referentiel() with { ClientEdi = true });
        Assert.Contains(r.Anomalies, a => a.Bloquante && a.Message.Contains("EDI"));
    }

    // ---------- Jeux d'essai ----------
    private static FeuilleImport Feuille(params object?[][] lignes)
    {
        using var classeur = new XLWorkbook();
        var feuille = classeur.AddWorksheet("Commande");
        for (var i = 0; i < lignes.Length; i++)
            for (var j = 0; j < lignes[i].Length; j++)
            {
                var cellule = feuille.Cell(i + 1, j + 1);
                switch (lignes[i][j])
                {
                    case null: break;
                    case string s: cellule.Value = s; break;
                    case DateTime d: cellule.Value = d; break;
                    case int n: cellule.Value = n; break;
                    case double d: cellule.Value = d; break;
                    case decimal d: cellule.Value = (double)d; break;
                }
            }
        using var flux = new MemoryStream();
        classeur.SaveAs(flux);
        return FeuilleImport.Lire("commande.xlsx", flux.ToArray());
    }

    // Fichier du modèle détail : titres en ligne 3, données à partir de la ligne 4 (référence col. C, prix E, quantité F,
    // texte G, appel H, date I) ; jour = jour de novembre 2026
    private static FeuilleImport FichierDetail(params (string Ref, int Qte, decimal? Prix, string Appel, int Jour)[] lignes) =>
        Feuille([.. new object?[][] { ["Commande"], [], ["", "", "Réf.", "Désignation", "Prix", "Qté", "Texte", "Appel", "Date"] },
            .. lignes.Select(l => new object?[] { null, l.Prix is null ? null : 7.25, l.Ref, null, l.Prix, l.Qte, l.Appel == "" ? null : $"Texte {l.Appel}",
                l.Appel, new DateTime(2026, 11, l.Jour) })]);

    private static ModeleImport ModeleDetail(GenerationLignes generation) => new()
    {
        Nom = "Détail", Type = TypeImport.Detail, Generation = generation, ReferenceImprimee = true, LigneTitres = 3, PremiereLigne = 4,
        Colonnes = new ColonnesImport { Article = 3, Designation = 4, Prix = 5, Quantite = 6, NumeroAppel = 8, DateLivraison = 9 },
    };

    private static M.Resultat Generer(FeuilleImport f, ModeleImport m, Func<OptionsImport, OptionsImport>? options = null,
        M.Referentiel? referentiel = null)
    {
        var o = new OptionsImport { Modele = m };
        return M.Generer(f, options is null ? o : options(o), referentiel ?? Referentiel());
    }

    private static M.ArticleImport Art(string code, string reference, Func<ArticleLigne, ArticleLigne>? modifier = null)
    {
        var fiche = SaisieLignesServiceTests.Article() with { Designation = "ETIQ A", Unite = "UN", Textes = [.. Enumerable.Repeat("", 19)] };
        return new M.ArticleImport(code, "", reference, 80m, modifier is null ? fiche : modifier(fiche));
    }

    private static M.Referentiel Referentiel() => new(
        Contexte: SaisieLignesServiceTests.Contexte() with { AdresseParDefaut = 1 },
        Articles: new Dictionary<string, IReadOnlyList<M.ArticleImport>>
        {
            ["REF-A"] = [Art("A001", "REF-A")],
            ["REF-B"] = [Art("B002", "REF-B")],
            ["REF-C"] = [Art("C003", "REF-C", a => a with { FractionnableCommande = false, Emballage = 500 })],
            ["REF-DOUBLE"] = [Art("D1", "REF-DOUBLE", a => a with { CompteClient = 999 }), Art("D2", "REF-DOUBLE", a => a with { CompteClient = 998 })],
            ["REF-CLOS"] = [Art("X1", "REF-CLOS", a => a with { Remplacement = "C" })],
            ["REF-UC"] = [Art("U1", "REF-UC", a => a with { SaisieEnUc = true, Emballage = 100 })],
            ["A001"] = [Art("A001", "REF-A")],
            ["B002"] = [Art("B002", "REF-B")],
            ["353 - 1311"] = [Art("353 - 1311", "", a => a with { Designation = "ETIQ PLANCHE" })],
        },
        Tnums: new Dictionary<string, long> { ["LM"] = 1000, ["UN"] = 1 },
        Adresses: new HashSet<int> { 1, 2, 4 },
        LignesALaDemande: [],
        LignesExistantes: 0,
        DerniereLigne: 0,
        DevisExiste: true,
        ClientEdi: false,
        Aujourdhui: Aujourdhui);

    // Extrait d'ImportCdeJD.Ini (production) : un modèle de planches et un modèle détail
    private const string Ini = """
        [General]
        NomRepertoire=K:\horticolor\SPG\
        NbTraitement=2
        TraitementEnCours=OXADIS 1
        [Traitement1]
        Nom=OXADIS 1
        NLigneDebut=4
        NLigneEntete=2
        TypeTraitement=2
        RefArt=A
        ColonneDe=16
        ColonneA=45
        LigneNAppelPlanche=1
        LigneQteGlobale=2
        ColNPose=8
        ColCodeSousRef=7
        ColMarque=9
        ColDesignationDossier=13
        ColDesignationSousRef=10
        ColRefCdeClientFinal=3
        ColCodeEmbClientFinal=6
        ColCodeClientFinal=14
        ColRefDossierHorti=3
        ColRefProduitClientFinal=5
        ColArticle=4
        ColDesLigneCde=10
        IntDesLigneCde=N
        ColNAppel=3
        ColPrixVente=2
        IntPrixVente=N
        ColUniteVente=0
        IntUniteVente=O
        ColPrixRevient=0
        IntPrixRevient=N
        ColDateLiv=1
        ColQteCdee=12
        [Traitement2]
        Nom=cde sans ss ref 1
        NLigneDebut=4
        NLigneEntete=3
        TypeTraitement=1
        RefArt=R
        ColDesignationsousRef=0
        GenLigne=2
        ColNAdrLivr=0
        ColArticle=3
        ColDesLigneCde=4
        IntDesLigneCde=N
        ColNAppel=8
        ColPrixVente=5
        IntPrixVente=N
        IntUniteVente=O
        ColDateLiv=9
        ColQteCdee=6
        """;
}

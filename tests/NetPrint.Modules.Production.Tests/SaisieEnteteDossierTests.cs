using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P2a : modification de l'en-tête d'un dossier de fabrication (DOS500 option 02)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class SaisieEnteteDossierTests
{
    private static ReferencesDossier Tout(bool devisCommande = false) => new(true, true, true, true, true, true, true, "V", true, true, true,
        true, devisCommande, true, true, true, (2026, 46), [true, true, true]);

    private static EnteteDossierSaisie Valide() => new()
    {
        Numero = 69315, Cle = "2", Type = TypeDossier.Of, Designation1 = "ÉTIQUETTES", Quantite = 60000, DateLivraison = new DateOnly(2026, 11, 20),
        EnlevementOuLivraison = "A", Port = "D", NbLieux = 1, AdresseLivraison = "F", TypeFacturation = "1",
    };

    private static List<string> Zones(EnteteDossierSaisie s, ReferencesDossier? r = null, bool tolerance = false) =>
        SaisieEnteteDossierService.Controler(SaisieEnteteDossierService.Normaliser(s), r ?? Tout(), tolerance).Select(e => e.Zone).ToList();

    [Fact]
    public void En_tete_complet_accepte() => Assert.Empty(Zones(Valide()));

    [Fact]
    public void Date_confirmee_initiale_par_defaut_celle_de_livraison()
    {
        var s = Valide();
        s.DateLivraison = new DateOnly(2026, 12, 4);
        Assert.Equal(new DateOnly(2026, 12, 4), SaisieEnteteDossierService.Normaliser(s).DateConfirmee);
        s.DateConfirmee = new DateOnly(2026, 11, 30);
        Assert.Equal(new DateOnly(2026, 11, 30), SaisieEnteteDossierService.Normaliser(s).DateConfirmee);
    }

    [Fact]
    public void Designation_et_livraison_obligatoires()
    {
        var s = Valide();
        (s.Designation1, s.DateLivraison, s.SemaineLivraison) = ("  ", null, null);
        Assert.Equal(["Designation1", "DateLivraison"], Zones(s));
    }

    [Fact]
    public void Semaine_seule_acceptee_si_elle_existe()
    {
        var s = Valide();
        (s.DateLivraison, s.SemaineLivraison, s.AnneeLivraison) = (null, 47, 2026);
        Assert.Empty(Zones(s));
        Assert.Equal(["SemaineLivraison"], Zones(s, Tout() with { SemaineExiste = false }));
    }

    [Fact]
    public void Semaine_sans_annee_demande_l_annee()
    {
        var s = Valide();
        (s.DateLivraison, s.SemaineLivraison, s.AnneeLivraison) = (null, 20, null);
        var erreurs = SaisieEnteteDossierService.Controler(SaisieEnteteDossierService.Normaliser(s), Tout(), false);
        Assert.Contains("année", Assert.Single(erreurs).Message);
    }

    [Fact]
    public void Ancien_dossier_sans_mode_de_livraison_ni_facturation_enregistrable()
    {
        var s = Valide();
        (s.EnlevementOuLivraison, s.Port, s.NbLieux, s.AdresseLivraison, s.TypeFacturation) = ("", "", null, "", "");
        Assert.Empty(Zones(s));
    }

    [Fact]
    public void Livraison_avant_la_commande_du_client_refusee()
    {
        var s = Valide();
        s.DateCommandeClient = new DateOnly(2026, 12, 1);
        Assert.Contains("DateLivraison", Zones(s));
    }

    [Fact]
    public void Enlevement_vide_port_lieux_et_adresse()
    {
        var s = Valide();
        s.EnlevementOuLivraison = "e";
        var n = SaisieEnteteDossierService.Normaliser(s);
        Assert.Equal(("E", "", null, ""), (n.EnlevementOuLivraison, n.Port, n.NbLieux, n.AdresseLivraison));
        Assert.Empty(Zones(s));
    }

    [Fact]
    public void Livraison_a_livrer_controle_port_lieux_adresse_et_fractionnement()
    {
        var s = Valide();
        s.Type = TypeDossier.CommandeSimple;
        (s.Port, s.NbLieux, s.AdresseLivraison, s.NbFractions, s.EspacementMois) = ("X", 0, "Z", 3, null);
        Assert.Equal(["Port", "NbLieux", "AdresseLivraison", "EspacementMois"], Zones(s));
    }

    // Pas de livraison pour un OF (production stockée, David 14/11) : zones de livraison ni affichées ni contrôlées
    [Fact]
    public void Of_sans_controle_de_livraison()
    {
        var s = Valide();
        (s.Port, s.NbLieux, s.AdresseLivraison, s.NbFractions, s.EspacementMois) = ("X", 0, "Z", 3, null);
        Assert.Empty(Zones(s));
    }

    [Fact]
    public void Devis_deja_commande_demande_confirmation()
    {
        var s = Valide();
        (s.Devis, s.VersionDevis, s.HypotheseDevis) = (43916, 1, 1);
        Assert.Equal(["ForcerDevisCommande"], Zones(s, Tout(devisCommande: true)));
        s.ForcerDevisCommande = true;
        Assert.Empty(Zones(s, Tout(devisCommande: true)));
    }

    [Fact]
    public void References_inconnues_signalees_sur_leur_zone()
    {
        var s = Valide();
        s.Type = TypeDossier.CommandeSimple;      // code vente : commande simple seulement
        (s.Representant, s.Fabricant, s.MachinePrincipale, s.Norme, s.CodeVente, s.CodeStat2) = (999, "zz", "x1", "n1", "Q", "S2");
        var r = Tout() with
        {
            RepresentantExiste = false, FabricantExiste = false, MachinePrincipaleExiste = false, NormeExiste = false, TypeCodeVente = "A",
            CodesStatExistent = [true, false, true],
        };
        Assert.Equal(["Representant", "Fabricant", "MachinePrincipale", "Norme", "CodeVente", "CodeStat2"], Zones(s, r));
    }

    // Revue du 16/11 : client facturé, code vente et adresse d'envoi de l'ARC ne concernent pas un OF
    [Fact]
    public void Facturation_et_ARC_ignores_pour_un_OF()
    {
        var s = Valide();
        (s.CompteGeneralFacture, s.CompteClientFacture, s.CodeVente, s.AdresseArc) = (411000, 99, "Q", 7);
        var r = Tout() with { ClientFactureExiste = false, TypeCodeVente = "A", AdresseArcExiste = false };
        Assert.Empty(Zones(s, r));
        s.Type = TypeDossier.CommandeSimple;
        Assert.Equal(["CompteClientFacture", "CodeVente", "AdresseArc"], Zones(s, r));
    }

    [Fact]
    public void Nombre_d_elements_et_liasses_bornes()
    {
        var s = Valide();
        (s.NbElements, s.NbLiasses) = (100, 1000);
        Assert.Equal(["NbElements", "NbLiasses"], Zones(s));
    }

    [Fact]
    public void Bat_maquette_formats_et_exemplaires()
    {
        var s = Valide();
        (s.Bat, s.TypeBat, s.DateBat) = (true, "X", new DateOnly(2026, 12, 31));
        (s.Maquette, s.DateMaquette) = (true, null);
        (s.LargeurFini, s.HauteurFini, s.LargeurOuvert, s.HauteurOuvert) = (100, 50, 80, 50);
        (s.ExemplaireOuPli, s.NombreExemplaires) = ("E", null);
        Assert.Equal(["TypeBat", "DateBat", "DateMaquette", "LargeurOuvert", "NombreExemplaires"], Zones(s));
        // Sans BAT : ni type ni date gardés
        s.Bat = false;
        var n = SaisieEnteteDossierService.Normaliser(s);
        Assert.Equal(("", (DateOnly?)null), (n.TypeBat, n.DateBat));
    }

    [Fact]
    public void Conditions_de_reglement()
    {
        var s = Valide();
        s.Type = TypeDossier.CommandeSimple;
        (s.Echeance, s.ModeReglement, s.Le, s.Arrete, s.Releve, s.TypeFacturation) = (35, "", 32, -1, "X", "3");
        Assert.Equal(["Echeance", "ModeReglement", "Le", "Arrete", "Releve", "TypeFacturation"], Zones(s));
        s.Echeance = 30;
        Assert.Contains("ModeReglement", Zones(s));
    }

    // Revue du 16/11 : un OF ne se facture pas, ses conditions de règlement ne sont ni affichées ni contrôlées
    [Fact]
    public void Conditions_de_reglement_ignorees_pour_un_OF()
    {
        var s = Valide();
        (s.Echeance, s.ModeReglement, s.Le, s.Arrete, s.Releve, s.TypeFacturation) = (35, "", 32, -1, "X", "3");
        Assert.Empty(Zones(s));
    }

    [Theory]
    [InlineData(10000, 500, 5, true)]
    [InlineData(10000, 551, 5, true)]     // 500 attendus, ± 0,5 % de 10 000 (50) et 1 exemplaire
    [InlineData(10000, 552, 5, false)]
    [InlineData(10000, 100, 5, false)]
    public void Tolerance_coherente_a_un_demi_pour_cent(long quantite, long tolerance, double pourcentage, bool attendu) =>
        Assert.Equal(attendu, SaisieEnteteDossierService.ToleranceCoherente(quantite, tolerance, (decimal)pourcentage));

    [Fact]
    public void Tolerance_obligatoire_selon_DOS005()
    {
        Assert.Equal(["PourcentageTolerance"], Zones(Valide(), tolerance: true));
        var s = Valide();
        s.PourcentageTolerance = 5;
        Assert.Empty(Zones(s, tolerance: true));
    }

    [Theory]
    [InlineData("14:30", true, 14.30)]
    [InlineData("24:59", true, 24.59)]
    [InlineData("25:00", false, 0)]
    [InlineData("14h30", false, 0)]
    public void Heure_de_livraison_en_hh_mm(string saisie, bool valide, double numerique)
    {
        Assert.Equal(valide, SaisieEnteteDossierService.HeureValide(saisie));
        Assert.Equal((decimal)numerique, SaisieEnteteDossierService.HeureNumerique(saisie));
        if (valide) Assert.Equal(saisie, SaisieEnteteDossierService.HeureTexte((decimal)numerique));
    }

    [Fact]
    public void Un_OF_n_ecrit_ni_prix_ni_unite_une_commande_simple_si()
    {
        var of = Valide();
        Assert.DoesNotContain(SaisieEnteteDossierDb2.ColonnesEcrites(of), c => c.Colonne is "CCPXVE" or "CCPAVE" or "CCUNIT");
        of.Type = TypeDossier.CommandeSimple;
        Assert.Contains(SaisieEnteteDossierDb2.ColonnesEcrites(of), c => c.Colonne == "CCPXVE");
    }

    [Fact]
    public void Empreinte_change_avec_une_zone() =>
        Assert.NotEqual(SaisieEnteteDossierService.Empreinte(Valide()), SaisieEnteteDossierService.Empreinte(Valide() is var v ? Modifie(v) : v));

    private static EnteteDossierSaisie Modifie(EnteteDossierSaisie e)
    {
        e.Designation2 = "AUTRE";
        return e;
    }

    // ---------- Base de test ----------
    [FactDb2]
    public async Task Lecture_de_l_en_tete_d_un_OF_reel()
    {
        var e = await new SaisieEnteteDossierDb2(BaseDeTest.Configuration).LireAsync(9, 96334, "4", null, default);
        Assert.NotNull(e);
        Assert.Equal(TypeDossier.Of, e.Type);
        Assert.Equal(43916, e.Devis);
        Assert.Equal(140000, e.Quantite);
        Assert.True(e.Solde);
        Assert.Null(await new SaisieEnteteDossierDb2(BaseDeTest.Configuration).LireAsync(9, 96334, "8", null, default));   // la commande
    }

    [FactDb2]
    public async Task Contexte_et_references_de_la_societe_9()
    {
        var d = new SaisieEnteteDossierDb2(BaseDeTest.Configuration);
        var c = await d.ContexteAsync(9, "QSECOFR", SaisieEnteteDossierService.ProgrammeDroits, default);
        Assert.NotEmpty(c.TypesProduction);
        var e = (await d.LireAsync(9, 96334, "4", null, default))!;
        var r = await d.VerifierAsync(9, e, e, default);
        Assert.True(r.DevisExiste);
        Assert.False(r.DevisDejaCommande);   // même devis que le dossier : pas de confirmation demandée
        Assert.True(r.RepresentantExiste);
    }

    // Écriture sur le dossier d'essai 69315/2 (société 8) : désignation 2 et date de livraison changées, puis valeurs brutes
    // de AB001 et dates des articles AB0020 remises telles quelles ; historique et marqueurs de l'essai retirés
    [FactDb2Ecriture]
    public async Task Modification_puis_restauration_du_dossier_d_essai()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        var d = new SaisieEnteteDossierDb2(BaseDeTest.Configuration);
        var avant = (await d.LireAsync(8, 69315, "2", null, default))!;
        avant.Empreinte = SaisieEnteteDossierService.Empreinte(avant);
        var colonnes = SaisieEnteteDossierDb2.ColonnesEcrites(avant).Select(c => c.Colonne)
            .Concat(["CCPXVE", "CCPAVE", "CCUNIT"]).Distinct().ToList();
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        var brut = new object[colonnes.Count];
        await using (var lecture = cnx.CreateCommand())
        {
            lecture.CommandText = $"SELECT {string.Join(", ", colonnes)} FROM {b}.AB001 WHERE RSOC = 8 AND RDOSS = 69315 AND CCDCLE = '2'";
            await using var rd = await lecture.ExecuteReaderAsync();
            Assert.True(await rd.ReadAsync());
            rd.GetValues(brut);
        }
        var dates = new List<(object Ligne, object Date)>();
        await using (var lecture = cnx.CreateCommand())
        {
            lecture.CommandText = $"SELECT LALIG, LADTFF FROM {b}.AB0020 WHERE RSOC = 8 AND RDOSS = 69315 AND LADCLE = '2'";
            await using var rd = await lecture.ExecuteReaderAsync();
            while (await rd.ReadAsync()) dates.Add((rd.GetValue(0), rd.GetValue(1)));
        }

        var debut = DateTime.Now.AddSeconds(-1);
        var modifie = avant.Copier();
        (modifie.Designation2, modifie.DateLivraison) = ("ESSAI P2A", avant.DateLivraison!.Value.AddDays(7));
        try
        {
            var infos = await d.ModifierAsync(8, "ESSAI", modifie, avant, SaisieEnteteDossierService.Empreinte, default);
            Assert.NotNull(infos);
            var relu = (await d.LireAsync(8, 69315, "2", null, default))!;
            Assert.Equal("ESSAI P2A", relu.Designation2);
            Assert.Equal(modifie.DateLivraison, relu.DateLivraison);
            // Empreinte périmée : refusée
            Assert.Null(await d.ModifierAsync(8, "ESSAI", modifie, avant, SaisieEnteteDossierService.Empreinte, default));
        }
        finally
        {
            async Task Executer(string sql, params object?[] valeurs)
            {
                await using var cmd = cnx.CreateCommand();
                cmd.CommandText = sql;
                foreach (var v in valeurs) cmd.Parameters.Valeur(v);
                await cmd.ExecuteNonQueryAsync();
            }
            await Executer($"UPDATE {b}.AB001 SET {string.Join(", ", colonnes.Select(c => c + " = ?"))} WHERE RSOC = 8 AND RDOSS = 69315 AND CCDCLE = '2'",
                brut);
            foreach (var (ligne, date) in dates)
                await Executer($"UPDATE {b}.AB0020 SET LADTFF = ? WHERE RSOC = 8 AND RDOSS = 69315 AND LADCLE = '2' AND LALIG = ?", date, ligne);
            var jour = BaseDb2.AAAAMMJJ(DateOnly.FromDateTime(debut));
            var heure = debut.Hour * 10000 + debut.Minute * 100 + debut.Second;
            await Executer($"DELETE FROM {b}.DOS040 WHERE RSOC = 8 AND RDOSS = 69315 AND HICLE = '2' AND HIDTMA * 10000 + HIDTMM * 100 + HIDTMJ = ? AND HIHEUR >= ?",
                jour, heure);
            await Executer($"DELETE FROM {b}.DIR100 WHERE RSOC = 8 AND RDOSS = 69315 AND CCDCLE = '2' AND MDDATE = ? AND MDHEUR >= ?", jour, heure);
        }
        var final = (await d.LireAsync(8, 69315, "2", null, default))!;
        Assert.Equal(SaisieEnteteDossierService.Empreinte(avant), SaisieEnteteDossierService.Empreinte(final));
    }

    // Agenda d'une commande simple (EVE100 9001) sur le dossier d'essai 62400/1 (société 8) : BAT coché avec une date (événement
    // créé si DOS030 a le type 9001), puis décoché (événement retiré) ; en-tête brut remis, marqueurs et historique retirés
    [FactDb2Ecriture]
    public async Task Agenda_du_BAT_d_une_commande_simple()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        var d = new SaisieEnteteDossierDb2(BaseDeTest.Configuration);
        var avant = (await d.LireAsync(8, 62400, "1", null, default))!;
        Assert.Equal(TypeDossier.CommandeSimple, avant.Type);
        Assert.False(avant.Bat);
        avant.Empreinte = SaisieEnteteDossierService.Empreinte(avant);
        var colonnes = SaisieEnteteDossierDb2.ColonnesEcrites(avant).Select(c => c.Colonne).ToList();
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        async Task<object?> Valeur(string sql)
        {
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = sql;
            return await cmd.ExecuteScalarAsync();
        }
        async Task Executer(string sql, params object?[] valeurs)
        {
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = sql;
            foreach (var v in valeurs) cmd.Parameters.Valeur(v);
            await cmd.ExecuteNonQueryAsync();
        }
        var brut = new object[colonnes.Count];
        await using (var lecture = cnx.CreateCommand())
        {
            lecture.CommandText = $"SELECT {string.Join(", ", colonnes)} FROM {b}.AB001 WHERE RSOC = 8 AND RDOSS = 62400 AND CCDCLE = '1'";
            await using var rd = await lecture.ExecuteReaderAsync();
            Assert.True(await rd.ReadAsync());
            rd.GetValues(brut);
        }
        var typeParametre = Convert.ToInt32(await Valeur($"SELECT COUNT(*) FROM {b}.DOS030 WHERE RSOC = 8 AND TETYPE = '9001'")) > 0;
        const string evenements = "FROM {0}.EVE100 WHERE RSOC = 8 AND EVTYPE = '9001' AND EVDOSS = 62400 AND EVDCLE = '1'";
        var avantEvenements = Convert.ToInt32(await Valeur($"SELECT COUNT(*) {string.Format(evenements, b)}"));
        var debut = DateTime.Now.AddSeconds(-1);
        try
        {
            var avecBat = avant.Copier();
            (avecBat.Bat, avecBat.TypeBat, avecBat.DateBat) = (true, "C", DateOnly.FromDateTime(DateTime.Today).AddDays(10));
            Assert.NotNull(await d.ModifierAsync(8, "ESSAI", avecBat, avant, SaisieEnteteDossierService.Empreinte, default));
            var apres = Convert.ToInt32(await Valeur($"SELECT COUNT(*) {string.Format(evenements, b)}"));
            Assert.Equal(avantEvenements + (typeParametre && avantEvenements == 0 ? 1 : 0), apres);

            var lu = (await d.LireAsync(8, 62400, "1", null, default))!;
            lu.Empreinte = SaisieEnteteDossierService.Empreinte(lu);
            var sansBat = lu.Copier();
            sansBat.Bat = false;
            Assert.NotNull(await d.ModifierAsync(8, "ESSAI", SaisieEnteteDossierService.Normaliser(sansBat), lu, SaisieEnteteDossierService.Empreinte, default));
            Assert.Equal(0, Convert.ToInt32(await Valeur($"SELECT COUNT(*) {string.Format(evenements, b)} AND EVART = ' '")));
        }
        finally
        {
            await Executer($"UPDATE {b}.AB001 SET {string.Join(", ", colonnes.Select(c => c + " = ?"))} WHERE RSOC = 8 AND RDOSS = 62400 AND CCDCLE = '1'", brut);
            var jour = BaseDb2.AAAAMMJJ(DateOnly.FromDateTime(debut));
            var heure = debut.Hour * 10000 + debut.Minute * 100 + debut.Second;
            await Executer($"DELETE FROM {b}.DOS040 WHERE RSOC = 8 AND RDOSS = 62400 AND HICLE = '1' AND HIDTMA * 10000 + HIDTMM * 100 + HIDTMJ = ? AND HIHEUR >= ?",
                jour, heure);
            await Executer($"DELETE FROM {b}.DIR100 WHERE RSOC = 8 AND RDOSS = 62400 AND CCDCLE = '1' AND MDDATE = ? AND MDHEUR >= ?", jour, heure);
        }
    }
}

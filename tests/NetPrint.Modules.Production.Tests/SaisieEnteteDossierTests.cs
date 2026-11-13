using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P2a : modification de l'en-tête d'un dossier de fabrication (DOS500 option 02)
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
        (s.Port, s.NbLieux, s.AdresseLivraison, s.NbFractions, s.EspacementMois) = ("X", 0, "Z", 3, null);
        Assert.Equal(["Port", "NbLieux", "AdresseLivraison", "EspacementMois"], Zones(s));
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
        (s.Representant, s.Fabricant, s.MachinePrincipale, s.Norme, s.CodeVente, s.CodeStat2) = (999, "zz", "x1", "n1", "Q", "S2");
        var r = Tout() with
        {
            RepresentantExiste = false, FabricantExiste = false, MachinePrincipaleExiste = false, NormeExiste = false, TypeCodeVente = "A",
            CodesStatExistent = [true, false, true],
        };
        Assert.Equal(["Representant", "Fabricant", "MachinePrincipale", "Norme", "CodeVente", "CodeStat2"], Zones(s, r));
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
        (s.Echeance, s.ModeReglement, s.Le, s.Arrete, s.Releve, s.TypeFacturation) = (35, "", 32, -1, "X", "3");
        Assert.Equal(["Echeance", "ModeReglement", "Le", "Arrete", "Releve", "TypeFacturation"], Zones(s));
        s.Echeance = 30;
        Assert.Contains("ModeReglement", Zones(s));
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

    // Écriture sur le dossier d'essai 69315/2 (société 8) : désignation 2 et date de livraison changées puis remises
    [FactDb2Ecriture]
    public async Task Modification_puis_restauration_du_dossier_d_essai()
    {
        var d = new SaisieEnteteDossierDb2(BaseDeTest.Configuration);
        var avant = (await d.LireAsync(8, 69315, "2", null, default))!;
        avant.Empreinte = SaisieEnteteDossierService.Empreinte(avant);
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
            var actuel = (await d.LireAsync(8, 69315, "2", null, default))!;
            actuel.Empreinte = SaisieEnteteDossierService.Empreinte(actuel);
            var remis = avant.Copier();
            remis.Empreinte = actuel.Empreinte;
            await d.ModifierAsync(8, "ESSAI", remis, actuel, SaisieEnteteDossierService.Empreinte, default);
            // Historique écrit par l'essai retiré
            await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
            await cnx.OpenAsync();
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = $"DELETE FROM {BaseDb2.Bibliotheque(BaseDeTest.Configuration)}.DOS040 WHERE RSOC = 8 AND RDOSS = 69315 AND HICLE = '2' "
                + "AND HIDTMA * 10000 + HIDTMM * 100 + HIDTMJ = ? AND HIHEUR >= ?";
            cmd.Parameters.Valeur(BaseDb2.AAAAMMJJ(DateOnly.FromDateTime(debut)));
            cmd.Parameters.Valeur(debut.Hour * 10000 + debut.Minute * 100 + debut.Second);
            await cmd.ExecuteNonQueryAsync();
        }
        var final = (await d.LireAsync(8, 69315, "2", null, default))!;
        Assert.Equal(SaisieEnteteDossierService.Empreinte(avant), SaisieEnteteDossierService.Empreinte(final));
    }
}

using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Tests.Commandes;

// Règles de la consultation des commandes : contrôles des critères, droits, valeur d'une ligne, état, regroupement
public class ConsultationCommandesServiceTests
{
    // ---------- Contrôles (Controle de FEN_Historiquedossiers) ----------
    public static TheoryData<CriteresCommandes, string> CriteresRefuses() => new()
    {
        { new CriteresCommandes(), "Vous devez renseigner au moins un critère." },
        { new CriteresCommandes { CompteGeneral = 411000, TypeCommande = "3", AvecSoldees = true, Enseigne = "A", FiniLargeur = 10 },
          "Vous devez renseigner au moins un critère." },
        { new CriteresCommandes { Produit = 12 }, "Le client doit être renseigné." },
        { new CriteresCommandes { Numero = 1, SousCategorie = "01" }, "La catégorie doit être renseignée." },
        { new CriteresCommandes { Numero = 1, Indice = "01" }, "L'article doit être renseigné." },
        { new CriteresCommandes { Cle = "A", Representant = 3 }, "Le n° de commande doit être renseigné." },
        { new CriteresCommandes { DateDu = new(2026, 2, 1), DateAu = new(2026, 1, 1) },
          "La date de début doit être inférieure ou égale à la date de fin." },
        { new CriteresCommandes { LivraisonDu = new(2026, 2, 1), LivraisonAu = new(2026, 1, 1) },
          "La date de livraison de début doit être inférieure ou égale à celle de fin." },
    };

    [Theory]
    [MemberData(nameof(CriteresRefuses))]
    public void Criteres_refuses(CriteresCommandes c, string message) =>
        Assert.Equal(message, Assert.Throws<RegleMetierException>(() => ConsultationCommandesService.Controler(c)).Message);

    public static TheoryData<CriteresCommandes> CriteresAcceptes() => new()
    {
        new CriteresCommandes { Numero = 12345 },
        new CriteresCommandes { CompteGeneral = 411000, CompteClient = 1 },
        new CriteresCommandes { CompteGeneral = 411000, CompteClient = 1, Produit = 42 },
        new CriteresCommandes { Representant = 5 },
        new CriteresCommandes { Article = "ABC*", Indice = "01" },
        new CriteresCommandes { Categorie = "$1", SousCategorie = "01" },
        new CriteresCommandes { DateDu = new(2026, 1, 1) },
        new CriteresCommandes { LivraisonAu = new(2026, 1, 1) },
        new CriteresCommandes { Designation = "étiquette" },
        new CriteresCommandes { NumeroAppel = "A1" },
        new CriteresCommandes { BonLivraison = 9 },
        new CriteresCommandes { Facture = 9 },
    };

    [Theory]
    [MemberData(nameof(CriteresAcceptes))]
    public void Criteres_acceptes(CriteresCommandes c) => ConsultationCommandesService.Controler(c);

    // ---------- Droits (IDroits, traduits vers PRT000P1 DOS500C) ----------
    [Fact]
    public async Task Sans_parametrage_tout_est_permis() =>
        Assert.Equal(DroitsCommandes.Tous, await new DroitsSimules().DroitsCommandesAsync(default));

    [Fact]
    public async Task Options_interdites_par_double_etoile()
    {
        //                         Total  Création Modif  Suppr  Visu  Calcul Édition MAJ
        var d = await new DroitsSimules { Options = ["", "**", "", "**", "", "", "**", ""] }.DroitsCommandesAsync(default);
        // Solder et réactiver suivent la création (même option AOPT02 dans l'ancien système)
        Assert.Equal(new DroitsCommandes(Creer: false, Modifier: true, Supprimer: false, Editer: false, Solder: false), d);
    }

    [Fact]
    public async Task Options_lues_sur_le_programme_DOS500C()
    {
        var droits = new DroitsSimules { Options = ["", "", "**", "", "", "", "", ""] };
        Assert.Equal(new DroitsCommandes(Creer: true, Modifier: false, Supprimer: true, Editer: true, Solder: true),
            await droits.DroitsCommandesAsync(default));
        Assert.All(droits.ProgrammesLus, p => Assert.Equal("DOS500C", p));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(12, 12)]
    [InlineData(0, 0)]   // profil limité sans représentant (RREPR vide) : reste limité, comme l'ancienne lecture
    public async Task Representant_impose_lu_sur_la_portee_des_commandes(int? limite, int? attendu) =>
        Assert.Equal(attendu, await new DroitsSimules { RepresentantImpose = limite }.RepresentantImposeAsync(default));

    [Fact]
    public void Portee_limitee_sans_representant_reste_limitee() =>
        Assert.Equal(0, LectureDroitsCommandes.RepresentantImpose(new NetPrint.Socle.Droits.Portee(true, null)));

    // ---------- Valeur d'une ligne ----------
    [Theory]
    [InlineData(12.5, 1000, 1000, 12.5)]          // prix au mille
    [InlineData(2, 150, 1, 300)]                   // prix unitaire
    [InlineData(450, 5000, 999999999, 450)]        // « Le tout » : prix forfaitaire
    [InlineData(450, 5000, 0, 450)]                // unité sans diviseur
    [InlineData(10, 333, 1000, 3.33)]              // arrondi au centime
    [InlineData(10, 335, 1000, 3.35)]
    [InlineData(450, 0, 999999999, 0)]             // « à la demande » entièrement appelée : rien
    [InlineData(12.5, 0, 1000, 0)]
    public void Valeur_d_une_ligne(decimal prix, int quantite, long tnum, decimal attendu) =>
        Assert.Equal(attendu, ConsultationCommandesService.Valeur(prix, quantite, tnum));

    // ---------- État d'une commande ----------
    [Fact]
    public void Commande_soldee_quelles_que_soient_les_lignes() =>
        Assert.Equal(EtatCommande.Soldee, ConsultationCommandesService.Etat(true, [Ligne(quantite: 10, livree: 0)]));

    [Fact]
    public void Commande_sans_ligne_en_cours() =>
        Assert.Equal(EtatCommande.EnCours, ConsultationCommandesService.Etat(false, []));

    [Fact]
    public void Toutes_les_lignes_fermes_livrees() =>
        Assert.Equal(EtatCommande.Livree, ConsultationCommandesService.Etat(false,
            [Ligne(quantite: 10, livree: 10), Ligne(quantite: 5, livree: 6), Ligne(quantite: 100, livree: 0, aLaDemande: true)]));

    [Fact]
    public void Une_partie_livree() =>
        Assert.Equal(EtatCommande.PartiellementLivree, ConsultationCommandesService.Etat(false,
            [Ligne(quantite: 10, livree: 10), Ligne(quantite: 5, livree: 0)]));

    [Fact]
    public void Lignes_soldees_ignorees() =>
        Assert.Equal(EtatCommande.Livree, ConsultationCommandesService.Etat(false,
            [Ligne(quantite: 10, livree: 10), Ligne(quantite: 5, livree: 0, soldee: true)]));

    [Fact]
    public void Rien_de_livre() =>
        Assert.Equal(EtatCommande.EnCours, ConsultationCommandesService.Etat(false, [Ligne(quantite: 10, livree: 0)]));

    // ---------- Regroupement ----------
    [Fact]
    public void Lignes_regroupees_par_commande_dans_l_ordre_de_lecture()
    {
        var commandes = ConsultationCommandesService.Regrouper(
        [
            Brut(200, "A", 1), Brut(200, "A", 2), Brut(150, "B", 1),
        ]);
        Assert.Equal(["00200/A", "00150/B"], commandes.Select(c => c.Numero));
        Assert.Equal(2, commandes[0].NbLignes);
        Assert.Equal(1, commandes[1].NbLignes);
    }

    [Fact]
    public void Commande_sans_ligne_lue_sans_ligne()
    {
        var c = Assert.Single(ConsultationCommandesService.Regrouper([Brut(300, "C", 0) with { Dnstat = "", Dnart = "" }]));
        Assert.Equal(0, c.NbLignes);
        Assert.Equal(0m, c.Valeur);
        Assert.Null(c.TauxLivraison);
    }

    [Fact]
    public void Mise_en_forme_de_la_commande()
    {
        var l1 = Brut(200, "A", 1) with { Dndliv = 20261120, Dnpus = 12.5m, Dnqtec = 2000, Dnqtel = 1000, Tnum = 1000 };
        var l2 = Brut(200, "A", 2) with { Dndliv = 20261105, Dnpus = 100m, Dnqtec = 1, Tnum = 999999999, Dnopt2 = "" };
        var l3 = Brut(200, "A", 3) with { Dndliv = 20261101, Dnsold = "O", Dnqtec = 5, Dnpus = 1, Tnum = 1 };
        var c = Assert.Single(ConsultationCommandesService.Regrouper([l1, l2, l3]));

        Assert.Equal("411000 1234", c.Client);
        Assert.Equal("Étiquettes Ligne 2", c.Designation);
        Assert.Equal("12 MARTIN", c.Representant);
        Assert.Equal(new DateOnly(2026, 11, 5), c.DateLivraison);   // première date des lignes non soldées
        Assert.Equal(25m + 100m + 5m, c.Valeur);
        Assert.Equal(EtatCommande.PartiellementLivree, c.Etat);
        Assert.Null(c.DateSolde);
    }

    [Fact]
    public void Ligne_gratuite_sans_valeur_et_libelles_de_prix()
    {
        var c = Assert.Single(ConsultationCommandesService.Regrouper(
        [
            Brut(1, "A", 1) with { Dnopt2 = "O", Dnpus = 50 },
            Brut(1, "A", 2) with { Dnopt5 = "O", Dnpus = 0 },
        ]));
        Assert.Equal(0m, c.Lignes[0].Valeur);
        Assert.Equal("Gratuit", c.Lignes[0].Prix);
        Assert.Equal("Prix à définir", c.Lignes[1].Prix);
    }

    [Fact]
    public void Ligne_soldee_sans_reste_a_livrer()
    {
        var c = Assert.Single(ConsultationCommandesService.Regrouper([Brut(1, "A", 1) with { Dnsold = "O", Dnqter = 2500 }]));
        Assert.Equal(0, c.Lignes[0].ResteALivrer);
    }

    [Fact]
    public void Ligne_a_la_demande_et_appel_de_livraison()
    {
        var c = Assert.Single(ConsultationCommandesService.Regrouper(
        [
            Brut(1, "A", 1) with { Dnstat = "3" },
            Brut(1, "A", 2) with { Dnstat = "1", Dnlori = 1, Dnappe = "APP-7" },
        ]));
        Assert.True(c.Lignes[0].ALaDemande);
        Assert.False(c.Lignes[0].EstAppel);
        Assert.True(c.Lignes[1].EstAppel);
    }

    [Fact]
    public void Commande_soldee_avec_sa_date_de_solde()
    {
        var c = Assert.Single(ConsultationCommandesService.Regrouper([Brut(1, "A", 1) with { Cctags = "D", DateSolde = new(2026, 9, 30) }]));
        Assert.True(c.Soldee);
        Assert.Equal(new DateOnly(2026, 9, 30), c.DateSolde);
    }

    [Fact]
    public void Taux_de_livraison_des_lignes_fermes()
    {
        var c = Assert.Single(ConsultationCommandesService.Regrouper(
        [
            Brut(1, "A", 1) with { Dnqtec = 100, Dnqtel = 100 },
            Brut(1, "A", 2) with { Dnqtec = 300, Dnqtel = 500 },   // sur-livraison plafonnée à la quantité
            Brut(1, "A", 3) with { Dnqtec = 600, Dnqtel = 0 },
            Brut(1, "A", 4) with { Dnstat = "3", Dnqtec = 1000, Dnqtel = 0 },   // à la demande : ignorée
        ]));
        Assert.Equal(0.4m, c.TauxLivraison);
    }

    // ---------- Recherche (source de données factice) ----------
    [Fact]
    public async Task Le_representant_impose_remplace_la_saisie()
    {
        var source = new SourceFactice { RepresentantImpose = 12 };
        var service = Service(source);
        await service.RechercherAsync(new CriteresCommandes { Representant = 99 });
        Assert.Equal(12, source.DerniersCriteres!.Representant);
    }

    [Fact]
    public async Task Le_representant_impose_suffit_comme_critere()
    {
        var source = new SourceFactice { RepresentantImpose = 12 };
        var service = Service(source);
        await service.RechercherAsync(new CriteresCommandes());
        Assert.Equal(55, source.DerniereSociete);
    }

    [Fact]
    public async Task Compte_general_de_la_session_si_seul_l_auxiliaire_est_saisi()
    {
        var source = new SourceFactice();
        var service = Service(source);
        await service.RechercherAsync(new CriteresCommandes { CompteClient = 1234 });
        Assert.Equal(411000, source.DerniersCriteres!.CompteGeneral);
    }

    [Fact]
    public async Task Les_criteres_de_l_ecran_ne_sont_pas_modifies()
    {
        var source = new SourceFactice { RepresentantImpose = 12 };
        var service = Service(source);
        var criteres = new CriteresCommandes { Numero = 1, Representant = 99 };
        await service.RechercherAsync(criteres);
        Assert.Equal(99, criteres.Representant);
    }

    [Fact]
    public async Task Liste_coupee_au_maximum()
    {
        var source = new SourceFactice
        {
            Lignes = Enumerable.Range(1, LimitesRecherche.Maximum + 1).Select(i => Brut(i, "A", 1)).ToList(),
        };
        var service = Service(source);
        var r = await service.RechercherAsync(new CriteresCommandes { Representant = 1 });
        Assert.True(r.Tronque);
        Assert.Equal(LimitesRecherche.Maximum, r.Lignes.Count());
    }

    [Fact]
    public async Task Controle_avant_toute_lecture()
    {
        var source = new SourceFactice();
        var service = Service(source);
        await Assert.ThrowsAsync<RegleMetierException>(() => service.RechercherAsync(new CriteresCommandes()));
        Assert.Null(source.DerniersCriteres);
    }

    [Fact]
    public async Task Contexte_representant_et_droits_du_programme_DOS500C()
    {
        var u = new UtilisateurFactice();
        var droits = new DroitsSimules(u) { RepresentantImpose = 7, Options = ["", "", "**", "", "", "", "", ""] };
        var contexte = await new ConsultationCommandesService(new SourceFactice(), droits, u).LireContexteAsync();
        Assert.Equal(7, contexte.RepresentantImpose);
        Assert.False(contexte.Droits.Modifier);
        Assert.True(contexte.Droits.Creer);
        Assert.Contains("DOS500C", droits.ProgrammesLus);
    }

    [Fact]
    public async Task Sans_session_refuse()
    {
        var service = Service(new SourceFactice(), new UtilisateurFactice(UtilisateurConnecte.Anonyme));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RechercherAsync(new CriteresCommandes { Numero = 1 }));
    }

    // ---------- Fiche ----------
    [Fact]
    public async Task Fiche_introuvable()
    {
        var service = Service(new SourceFactice());
        Assert.Null(await service.LireAsync(new CleCommande(1, "A")));
    }

    [Fact]
    public async Task Fiche_d_un_autre_representant_invisible_si_representant_impose()
    {
        var source = new SourceFactice { RepresentantImpose = 99, Fiche = Fiche(Brut(1, "A", 1)) };   // commande du représentant 12
        Assert.Null(await Service(source).LireAsync(new CleCommande(1, "A")));
    }

    [Fact]
    public async Task Fiche_du_representant_impose_visible_et_cle_en_majuscules()
    {
        var source = new SourceFactice { RepresentantImpose = 12, Fiche = Fiche(Brut(1, "A", 1)) };
        var fiche = await Service(source).LireAsync(new CleCommande(1, " a "));
        Assert.NotNull(fiche);
        Assert.Equal("A", source.DerniereCle!.Cle);
        Assert.Equal(12, source.DernierRepresentant);   // le filtre est passé à la lecture
    }

    [Fact]
    public void Mise_en_forme_de_la_fiche()
    {
        var brut = Fiche(Brut(1, "A", 1) with { Dnpus = 2, Dnqtec = 100, Tnum = 1 }, Brut(1, "A", 2) with { Dnstat = "3" }) with { };
        brut = brut with
        {
            Entete = brut.Entete with
            {
                Ccfact = "2", Ccecal = "E", Ccport = "F", Ccdtsa = 2026, Ccdtss = 45, Cgenf = 411000, Cclif = 99,
                NomFactureEntete = "CENTRALE", Ccop11 = "O", Ccrcvd = "O", Ctxrm = 5,
            },
        };
        var f = ConsultationCommandesService.VersFiche(brut, DroitsCommandes.Tous);
        Assert.Equal("En totalité", f.Entete.TypeFacturation);
        Assert.Equal("Enlèvement par le client", f.Entete.Livraison);
        Assert.Equal("Franco", f.Entete.Port);
        Assert.Equal("S45/2026", f.Entete.SemaineLivraison);
        Assert.Equal("411000 99 CENTRALE", f.Entete.ClientFacture);
        Assert.True(f.Entete.NonModifiable);
        Assert.True(f.Entete.Revendeur);
        Assert.Equal(5, f.Entete.TauxRemise);
        Assert.Equal(200m, f.Entete.Valeur);
        Assert.Equal(2, f.Lignes.Count);
        Assert.True(f.Lignes[1].Ligne.ALaDemande);
    }

    [Fact]
    public void Client_facture_identique_au_client_non_affiche()
    {
        var brut = Fiche(Brut(1, "A", 1));
        brut = brut with { Entete = brut.Entete with { Cgenf = 411000, Cclif = 1234 } };
        Assert.Equal("", ConsultationCommandesService.VersFiche(brut, DroitsCommandes.Tous).Entete.ClientFacture);
    }

    [Theory]
    [InlineData("Virement", "VI", 30, 10, 0, "Virement · 30 jours, le 10")]
    [InlineData("", "LCR", 60, 0, 31, "LCR · 60 jours, arrêté au 31")]
    [InlineData("Chèque", "CH", 0, 0, 0, "Chèque")]
    [InlineData("", "", 0, 0, 0, "")]
    public void Reglement(string libelle, string mode, int jours, int le, int arrete, string attendu)
    {
        var e = Fiche(Brut(1, "A", 1)).Entete with { LibReglement = libelle, Ccmod = mode, Ccech = jours, Ccle = le, Ccart = arrete };
        Assert.Equal(attendu, ConsultationCommandesService.Reglement(e));
    }

    private static FicheBrute Fiche(params LigneCommandeBrute[] lignes) => new(
        new ComplementEnteteBrut(lignes[0], Ccfact: "1", Ccnint: "", Ccdtsa: 0, Ccdtss: 0, Cctxco: 0, Ccat: "", Ccscat: "",
            Ccprof: "", Ccecal: "A", Ccport: "D", Ccmod: "", LibReglement: "", Ccech: 0, Ccle: 0, Ccart: 0, Cccdev: "",
            Ccop11: "", Ccop10: "", Cgenf: 0, Cclif: 0, NomFactureEntete: "", Cctypv: "", Ccnaea: 0, Ctxrm: 0, Ccrcvd: ""),
        lignes.Select(l => (l, new ComplementLigneBrut("", "", "", 0, 0, "", "", "", 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, "", ""))).ToList(),
        [], [], [], []);

    // ---------- Jeux d'essai ----------
    private static LigneCommandeListe Ligne(int quantite, int livree, bool aLaDemande = false, bool soldee = false) =>
        new(new CleCommande(1, "A"), 1, "ART", "", "", "", "", aLaDemande, false, "", null, quantite, livree, 0,
            quantite - livree, 0, "", false, false, 0, "", 0, "", "", soldee, 0);

    internal static LigneCommandeBrute Brut(int dossier, string cle, int ligne) => new(
        Rdoss: dossier, Ccdcle: cle, Cctypc: "3", Rgen: 411000, Rcli: 1234, Cnom: "CLIENT TEST", NomFacture: "",
        Ccrefc: "PO-1", Ccdes1: "Étiquettes", Ccdes2: "Ligne 2", DateOuverture: new(2026, 10, 1), DateCommandeClient: null,
        DateLivraisonEntete: null, DateSolde: null, Cctags: "", Ccrep: 12, NomRepresentant: "MARTIN", Ccinat: "JD",
        Ccense: "", Dnnlig: ligne, Dnart: "ART" + ligne, Dnind: "", Arfimp: "", Dndesa: "Désignation " + ligne, Dnstat: "1",
        Dnlori: 0, Dnappe: "", Dndliv: 0, Dnqtec: 10, Dnqtel: 0, Dnqtef: 0, Dnqter: 10, Dnpus: 0, Dnuv: "U", Dnopt2: "",
        Dnopt5: "", Tnum: 1, Dnnorm: "", Amodel: 0, Afam: "", Asfam: "", Dnsold: "", Dnccom: 0, Texte: "", NbDocuments: 0);

    internal sealed class UtilisateurFactice(UtilisateurConnecte? u = null) : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() => Task.FromResult(u ?? new UtilisateurConnecte("DLP", 55, "TEST", 411000));
    }

    // Service sur la source factice ; ses droits (DroitsSimules) reprennent le représentant imposé et les options de la source
    private static ConsultationCommandesService Service(SourceFactice source, UtilisateurFactice? u = null)
    {
        u ??= new UtilisateurFactice();
        return new(source, new DroitsSimules(u) { RepresentantImpose = source.RepresentantImpose, Options = source.Options }, u);
    }

    internal sealed class SourceFactice : ISourceCommandes
    {
        // Lus par les droits simulés (Service), plus par la source
        public int? RepresentantImpose { get; init; }
        public IReadOnlyList<string>? Options { get; init; }
        public List<LigneCommandeBrute> Lignes { get; init; } = [];
        public CriteresCommandes? DerniersCriteres { get; private set; }
        public int DerniereSociete { get; private set; }

        public Task<IReadOnlyList<LigneCommandeBrute>> RechercherAsync(int societe, CriteresCommandes criteres, CancellationToken ct)
        {
            DerniereSociete = societe;
            DerniersCriteres = criteres;
            return Task.FromResult<IReadOnlyList<LigneCommandeBrute>>(Lignes);
        }

        public FicheBrute? Fiche { get; init; }
        public CleCommande? DerniereCle { get; private set; }

        public int? DernierRepresentant { get; private set; }

        public Task<FicheBrute?> LireFicheAsync(int societe, CleCommande cle, int? representant, CancellationToken ct)
        {
            DerniereCle = cle;
            DernierRepresentant = representant;
            return Task.FromResult(representant is null || Fiche?.Entete.Commune.Ccrep == representant ? Fiche : null);
        }
    }
}

using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Modules.Ventes.Tests.Commandes;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Droits des devis par le service unique IDroits (DroitsDevisCatalogue), sur des options PRT000P1 et une portée B000F
// simulées (DroitsSimules : les mêmes options pour tous les programmes, DEV100 comme PCCONSDEVI). Sans base, sauf le refus du
// récapitulatif (FactDb2, lecture seule : l'en-tête du devis est lu avant le contrôle du droit).
public sealed class DroitsDevisTests
{
    //                                       Total  Création Modif  Suppr  Visu  Calcul Édition MAJ
    private static readonly string[] TotalInterdit = ["**", "", "", "", "", "", "", ""];
    private static readonly string[] CreationInterdite = ["", "**", "", "", "", "", "", ""];
    private static readonly string[] ModificationInterdite = ["", "", "**", "", "", "", "", ""];

    [Fact]
    public async Task Total_interdit_refuse_tout()
    {
        var d = await new DroitsDevis(new DroitsSimules { Options = TotalInterdit }).LireAsync("DLP");

        Assert.Equal(new DroitsEcranDevis(Acces: false, Creation: false, Modification: false, Visualisation: false, Edition: false), d);
    }

    // Écart voulu n° 4 : devis.acceder regarde aussi PCCONSDEVI. DEV100 sans interdiction, PCCONSDEVI à « ** » en Total :
    // l'accès au module est refusé (donc la recherche des devis), mais devis.creer ne regarde que DEV100.
    [Fact]
    public async Task Total_interdit_sur_PCCONSDEVI_seul_refuse_l_acces_et_la_recherche_mais_pas_la_creation()
    {
        var droits = new DroitsSimules
        {
            Options = [],
            OptionsParProgramme = new Dictionary<string, IReadOnlyList<string>?> { ["PCCONSDEVI"] = TotalInterdit },
        };
        var service = new DroitsDevis(droits);

        var d = await service.LireAsync("DLP");
        Assert.False(d.Acces);
        Assert.True(d.Creation);
        Assert.True(await droits.PeutAsync(DroitsDevisCatalogue.Creer));
        Assert.False(await droits.PeutAsync(DroitsDevisCatalogue.Acceder));

        var consultation = new ConsultationDevisService(null!, new ConsultationCommandesServiceTests.UtilisateurFactice(), service);
        var ex = await Assert.ThrowsAsync<AccesRefuseException>(() => consultation.RechercherAsync(new CriteresDevis()));
        Assert.Equal("Votre profil n'a pas le droit d'accéder aux devis.", ex.Message);
    }

    [Fact]
    public async Task Creation_interdite_ne_refuse_que_la_creation()
    {
        var d = await new DroitsDevis(new DroitsSimules { Options = CreationInterdite }).LireAsync("DLP");

        Assert.Equal(new DroitsEcranDevis(Acces: true, Creation: false, Modification: true, Visualisation: true, Edition: true), d);
    }

    // Chaque rang de DEV100 ne retire que sa propriété : 2 = création, 3 = modification, 5 = détail, 7 = édition
    [Theory]
    [InlineData(2, nameof(DroitsEcranDevis.Creation))]
    [InlineData(3, nameof(DroitsEcranDevis.Modification))]
    [InlineData(5, nameof(DroitsEcranDevis.Visualisation))]
    [InlineData(7, nameof(DroitsEcranDevis.Edition))]
    public async Task Une_option_interdite_ne_retire_que_sa_propriete(int rang, string propriete)
    {
        var options = Enumerable.Range(1, 8).Select(r => r == rang ? "**" : "").ToArray();

        var d = await new DroitsDevis(new DroitsSimules { Options = options }).LireAsync("DLP");

        var attendu = DroitsEcranDevis.Tous with
        {
            Creation = propriete != nameof(DroitsEcranDevis.Creation),
            Modification = propriete != nameof(DroitsEcranDevis.Modification),
            Visualisation = propriete != nameof(DroitsEcranDevis.Visualisation),
            Edition = propriete != nameof(DroitsEcranDevis.Edition),
        };
        Assert.Equal(attendu, d);
        Assert.True(d.Acces);
    }

    // Récapitulatif PDF : l'en-tête du devis est lu sur NP11F avant le contrôle du droit (lecture seule). Un retour null au lieu
    // de l'exception voudrait dire que le devis n'a pas été lu, pas que le droit passe.
    [FactDb2]
    public async Task Editer_le_recapitulatif_sans_le_droit_leve_AccesRefuse()
    {
        var cle = ChargementDevisDb2Tests.DevisRecents(1)[0];
        //                       Total  Création Modif  Suppr  Visu  Calcul Édition MAJ
        string[] editionInterdite = ["", "", "", "", "", "", "**", ""];
        var droits = new DroitsSimules(new UtilisateurBase()) { Options = editionInterdite };
        var service = new ComplementsDevisService(new ComplementsDevisDb2(BaseDeTest.Configuration), new UtilisateurBase(), null!,
            new DroitsDevis(droits), droits);

        var ex = await Assert.ThrowsAsync<AccesRefuseException>(() => service.EditerRecapitulatifAsync(cle));

        Assert.Equal("Votre profil n'a pas le droit d'éditer les devis.", ex.Message);
    }

    private sealed class UtilisateurBase : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() =>
            Task.FromResult(new UtilisateurConnecte("NP11", BaseDeTest.Societe, "TEST", BaseDeTest.CompteGeneral));
    }

    [Fact]
    public async Task Sans_ligne_tout_est_permis()
    {
        var droits = new DroitsSimules();

        Assert.Equal(DroitsEcranDevis.Tous, await new DroitsDevis(droits).LireAsync("DLP"));
        // Une seule lecture par programme pour les cinq droits : DEV100 (options), PCCONSDEVI (accès au module)
        Assert.Equal(["DEV100", "PCCONSDEVI"], droits.ProgrammesLus.Order());
    }

    [Fact]
    public void Message_sans_nom_de_programme() =>
        Assert.Equal("Votre profil n'a pas le droit de créer des devis.", DroitsDevis.Message("de créer des devis"));

    [Theory]
    [InlineData(nameof(ModeSaisie.Modifier), "de modifier les devis")]
    [InlineData(nameof(ModeSaisie.Reactualisation), "de modifier les devis")]
    [InlineData(nameof(ModeSaisie.Copie), "de créer des devis")]
    [InlineData(nameof(ModeSaisie.NouvelleVersion), "de créer des devis")]
    public async Task Ouvrir_une_saisie_sans_le_droit_leve_AccesRefuse_avec_le_message(string nomMode, string action)
    {
        var mode = Enum.Parse<ModeSaisie>(nomMode);
        var options = action == "de modifier les devis" ? ModificationInterdite : CreationInterdite;
        var service = Saisie(new DroitsSimules { Options = options });

        var ex = await Assert.ThrowsAsync<AccesRefuseException>(() => service.OuvrirAsync(new CleDevis(12647, 0, 0, "C"), mode));

        Assert.Equal($"Votre profil n'a pas le droit {action}.", ex.Message);
    }

    [Fact]
    public async Task Ouvrir_une_creation_sans_le_droit_leve_AccesRefuse_avec_le_message()
    {
        var service = Saisie(new DroitsSimules { Options = CreationInterdite });

        var ex = await Assert.ThrowsAsync<AccesRefuseException>(() => service.OuvrirCreationAsync(Demande));

        Assert.Equal("Votre profil n'a pas le droit de créer des devis.", ex.Message);
    }

    // Hypothèses automatiques : un refus reste une erreur par hypothèse (comme l'InvalidOperationException d'avant)
    [Fact]
    public async Task Hypotheses_automatiques_sans_le_droit_de_creer_rendent_le_message_en_erreur()
    {
        var resultats = await Saisie(new DroitsSimules { Options = CreationInterdite })
            .CreerHypothesesAutoAsync(new CleDevis(12647, 0, 0, "C"), [new HypotheseAuto(1000, 0), new HypotheseAuto(2000, 0)]);

        Assert.Equal(2, resultats.Count);
        Assert.All(resultats, r =>
        {
            Assert.Null(r.Cle);
            Assert.Equal("Votre profil n'a pas le droit de créer des devis.", r.Erreur);
        });
    }

    [Fact]
    public async Task Controler_une_creation_sans_le_droit_rend_le_message_en_erreur()
    {
        var (erreurs, avertissements) = await Saisie(new DroitsSimules { Options = CreationInterdite })
            .ControlerCreationAsync(Demande);

        Assert.Equal(["Votre profil n'a pas le droit de créer des devis."], erreurs);
        Assert.Empty(avertissements);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(12, 12)]
    [InlineData(0, 0)]   // profil limité sans représentant : reste limité (0), jamais « tout »
    public async Task Representant_impose_lu_sur_la_portee_des_devis(int? limite, int? attendu) =>
        Assert.Equal(attendu, await new DroitsDevis(new DroitsSimules { RepresentantImpose = limite }).RepresentantImposeAsync());

    private static readonly DemandeCreation Demande = new("C", 411, 1, 0, "CAT", "", new DateTime(2026, 12, 8));

    // Le contrôle des droits précède toute lecture : les sources de données ne sont pas utilisées
    private static SaisieDevisService Saisie(DroitsSimules droits) =>
        new(null!, null!, null!, null!, null!, new ConsultationCommandesServiceTests.UtilisateurFactice(), null!, null!,
            new DroitsDevis(droits), droits);
}

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NetPrint.Modules.Facturation.Contrats;
using NetPrint.Modules.Facturation.Donnees;
using NetPrint.Modules.Facturation.Services;
using NetPrint.Noyau.Droits;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Facturation.Tests;

// Contrôles de droits des services de la facturation par IDroits (DroitsSimules : vrai service, options PRT000P1 simulées).
// Chaque refus garde son message d'avant la conversion. Un droit accordé se prouve en s'arrêtant au contrôle suivant, qui ne
// lit pas la base (critères, n° de compteur, facture introuvable) : les données des tests sans base n'ont pas de connexion.
// Les tests qui passent par l'accès à une facture (représentant limité) lisent la base de test (FactDb2) et refusent toujours
// le dernier droit exigé : la méthode s'arrête avant toute écriture.
public class DroitsFacturationTests
{
    // Données sans connexion : un contrôle oublié qui irait en base échoue au lieu de lire ou d'écrire NP11F
    private static readonly IConfiguration SansBase = new ConfigurationBuilder().Build();

    private static readonly UtilisateurConnecte Utilisateur = new("NP11", 8, "TEST", 411100);

    // Les 8 options PRT000P1, « ** » aux rangs donnés (1 = Total … 8 = MAJ)
    private static IReadOnlyList<string> Interdit(params int[] rangs) =>
        [.. Enumerable.Range(1, 8).Select(r => rangs.Contains(r) ? "**" : "")];

    private static DroitsSimules Droits(IReadOnlyList<string>? options = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>?>? parProgramme = null) =>
        new(new DroitsSimules.UtilisateurFactice(Utilisateur)) { Options = options, OptionsParProgramme = parProgramme };

    private static readonly IUtilisateurCourant Courant = new DroitsSimules.UtilisateurFactice(Utilisateur);

    // ---------- Messages d'aujourd'hui, mot pour mot ----------
    private const string RefusEdition = "Vous n'avez pas le droit d'éditer les factures en définitif (FAC200).";
    private const string RefusAnnulation = "Vous n'avez pas le droit d'éditer les factures en définitif (FAC200) : vous ne pouvez pas annuler une édition.";
    private const string RefusFacturationAuto = "Vous n'avez pas le droit de lancer la facturation automatique (FAC400).";
    private const string RefusComptabilisation = "Vous n'avez pas le droit de comptabiliser les factures (FAC210).";
    private const string RefusCompteurs = "Vous n'avez pas le droit de créer les compteurs de factures (FAC040).";
    private const string RefusCreer = "Vous n'avez pas le droit de créer des factures (FAC150).";
    private const string RefusModifier = "Vous n'avez pas le droit de modifier des factures (FAC150).";
    private const string RefusSupprimer = "Vous n'avez pas le droit de supprimer des factures (FAC150).";
    private const string RefusEnvoiAuto = "Vous n'avez pas le droit de lancer l'envoi automatique des factures (PCFACAUTO).";

    // ---------- Services ----------
    // Consultation sans facture : l'édition définitive s'arrête sur « n'existe pas » une fois le droit passé
    private sealed class SansFacture : IConsultationFactures
    {
        public Task<ResultatRecherche<FactureListe>> RechercherAsync(CriteresFactures criteres, CancellationToken ct = default) =>
            throw new InvalidOperationException("Recherche non attendue.");

        public Task<FicheFacture?> LireAsync(int numero, DateOnly date, CancellationToken ct = default) => Task.FromResult<FicheFacture?>(null);
    }

    private static EditionFacturesService Edition(IDroits droits) =>
        new(new SansFacture(), new ConsultationFacturesDb2(SansBase), new CalculFacturesDb2(SansBase), new EditionFacturesDb2(SansBase),
            new EditionDefinitiveDb2(SansBase, new CalculFacturesDb2(SansBase)), droits, null!, Courant);

    private static FacturationAutomatiqueService FacturationAuto(IDroits droits) =>
        new(new FacturationAutoDb2(SansBase), new EditionDefinitiveDb2(SansBase, new CalculFacturesDb2(SansBase)), droits, Courant);

    private static ComptabilisationService Comptabilisation(IDroits droits) =>
        new(new ComptabilisationDb2(SansBase), droits, null!, Courant, null!);

    private static CompteursFacturesService Compteurs(IDroits droits) => new(new FacturationAutoDb2(SansBase), droits, Courant);

    private static SaisieFacturesService Saisie(IDroits droits, IConfiguration? config = null, IUtilisateurCourant? courant = null)
    {
        config ??= SansBase;
        return new SaisieFacturesService(new FacturationAutoDb2(config), new SaisieFacturesDb2(config),
            new EditionDefinitiveDb2(config, new CalculFacturesDb2(config)), droits, new ConsultationFacturesDb2(config), courant ?? Courant);
    }

    private static EnvoiFacturesService Envoi(IDroits droits) =>
        new(new EnvoiFacturesDb2(SansBase), droits, null!, null!, null!, null!, null!, null!, Courant,
            NullLogger<EnvoiFacturesService>.Instance);

    // Critères qui s'arrêtent avant la base, une fois le droit passé
    private static readonly CriteresComptabilisation CriteresVides = new();
    private static readonly CriteresComptabilisation CriteresValides = new() { NumeroDu = 1, NumeroAu = 1 };
    private static readonly CriteresEnvoiAuto EnvoiInvalide = new() { Du = new DateOnly(2026, 2, 1), Au = new DateOnly(2026, 1, 1) };
    private static readonly DateOnly Jour = new(2026, 1, 1);

    private static async Task<AccesRefuseException> RefusAsync(Func<Task> action) => await Assert.ThrowsAsync<AccesRefuseException>(action);

    // ---------- Édition définitive : option Total de FAC200, pas son option Édition ----------
    [Fact]
    public async Task Edition_definitive_refusee_par_le_total_de_FAC200_pas_par_son_option_edition()
    {
        var total = Droits(parProgramme: new Dictionary<string, IReadOnlyList<string>?> { ["FAC200"] = Interdit(1) });
        Assert.Equal(RefusEdition, (await RefusAsync(() => Edition(total).EditerDefinitivementAsync(1, Jour))).Message);
        Assert.Equal(["FAC200"], total.ProgrammesLus);

        // Option Édition (rang 7) à « ** » : le droit passe, la facture introuvable est signalée
        var edition = Droits(parProgramme: new Dictionary<string, IReadOnlyList<string>?> { ["FAC200"] = Interdit(7) });
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => Edition(edition).EditerDefinitivementAsync(1, Jour));
        Assert.Contains("n'existe pas ou ne vous est pas accessible", e.Message);
        Assert.IsNotType<AccesRefuseException>(e);
        Assert.True(await edition.PeutAsync(DroitsFacturationCatalogue.EditerDefinitif));

        // Facturation automatique : FAC400 lit aussi son Total ; « générer et éditer » exige en plus le Total de FAC200
        var fac400 = Droits(parProgramme: new Dictionary<string, IReadOnlyList<string>?> { ["FAC400"] = Interdit(1) });
        Assert.Equal(RefusFacturationAuto, (await RefusAsync(() => FacturationAuto(fac400).SimulerAsync(new CriteresFacturationAuto()))).Message);
        Assert.True(await Droits(parProgramme: new Dictionary<string, IReadOnlyList<string>?> { ["FAC400"] = Interdit(7) })
            .PeutAsync(DroitsFacturationCatalogue.FacturationAutomatique));
        var fac200 = Droits(parProgramme: new Dictionary<string, IReadOnlyList<string>?> { ["FAC200"] = Interdit(1) });
        Assert.Equal(RefusEdition, (await RefusAsync(() => FacturationAuto(fac200).GenererAsync(new CriteresFacturationAuto(), true, ""))).Message);
        Assert.Equal(["FAC400", "FAC200"], fac200.ProgrammesLus);
    }

    // ---------- Comptabilisation (FAC210) ----------
    [Fact]
    public async Task Comptabiliser_refuse_par_le_total_ou_par_la_maj()
    {
        foreach (var rang in new[] { 1, 8 })
        {
            var droits = Droits(Interdit(rang));
            var e = await RefusAsync(() => Comptabilisation(droits).ComptabiliserAsync(CriteresValides, []));
            Assert.Equal(RefusComptabilisation, e.Message);
            Assert.Equal(["FAC210"], droits.ProgrammesLus);

            // Critères invalides : leur erreur d'abord, comme aujourd'hui
            var critere = await Assert.ThrowsAsync<RegleMetierException>(() => Comptabilisation(Droits(Interdit(rang))).ComptabiliserAsync(CriteresVides, []));
            Assert.Equal("Indiquez une période de factures ou une plage de n°.", critere.Message);
        }
        // Messages inter-sociétés : critères d'abord, puis le Total seul
        var messages = await Assert.ThrowsAsync<RegleMetierException>(() =>
            Comptabilisation(Droits(Interdit(1))).MessagesInterSocietesAsync(new CriteresComptabilisation { Regeneration = true }));
        Assert.Equal("Indiquez une période de factures ou une plage de n°.", messages.Message);
        Assert.Equal(RefusComptabilisation, (await RefusAsync(() =>
            Comptabilisation(Droits(Interdit(1))).MessagesInterSocietesAsync(new CriteresComptabilisation { NumeroDu = 1, NumeroAu = 1, Regeneration = true }))).Message);
    }

    [Fact]
    public async Task Preparer_la_comptabilisation_ignore_la_maj()
    {
        // Droit d'abord, même avec des critères invalides (comme aujourd'hui) : Total refusé
        Assert.Equal(RefusComptabilisation, (await RefusAsync(() => Comptabilisation(Droits(Interdit(1))).PreparerAsync(CriteresVides))).Message);
        Assert.Equal(RefusComptabilisation, (await RefusAsync(() => Comptabilisation(Droits(Interdit(1))).EditerJournalAsync(CriteresVides))).Message);

        // MAJ (rang 8) à « ** » : la préparation passe et rend l'erreur des critères
        var droits = Droits(Interdit(8));
        var journal = await Comptabilisation(droits).PreparerAsync(CriteresVides);
        Assert.Equal("Indiquez une période de factures ou une plage de n°.", Assert.Single(journal.Erreurs).Message);
        Assert.True(await droits.PeutAsync(DroitsFacturationCatalogue.PreparerComptabilisation));
        Assert.False(await droits.PeutAsync(DroitsFacturationCatalogue.Comptabiliser));

        // Critères valides, MAJ à « ** » : préparer et messages inter-sociétés passent le droit (Total seul) et vont lire les
        // factures ; sans base, c'est cette lecture qui échoue, pas un refus
        var preparation = await Record.ExceptionAsync(() => Comptabilisation(Droits(Interdit(8))).PreparerAsync(CriteresValides));
        Assert.NotNull(preparation);
        Assert.IsNotType<AccesRefuseException>(preparation);
        var messages = await Record.ExceptionAsync(() => Comptabilisation(Droits(Interdit(8)))
            .MessagesInterSocietesAsync(new CriteresComptabilisation { NumeroDu = 1, NumeroAu = 1, Regeneration = true }));
        Assert.NotNull(messages);
        Assert.IsNotType<AccesRefuseException>(messages);
    }

    // FAC200 n'est exigé que si l'édition définitive est demandée : simuler, ou créer sans éditer, ne le lisent pas
    [Fact]
    public async Task L_edition_definitive_n_est_exigee_que_si_elle_est_demandee()
    {
        var fac200 = Droits(parProgramme: new Dictionary<string, IReadOnlyList<string>?> { ["FAC200"] = Interdit(1) });
        var simulation = await Record.ExceptionAsync(() => FacturationAuto(fac200).SimulerAsync(new CriteresFacturationAuto()));
        Assert.IsNotType<AccesRefuseException>(simulation);
        Assert.Equal(["FAC400"], fac200.ProgrammesLus);

        var creation = await Record.ExceptionAsync(() =>
            Saisie(new DroitsRefuses(DroitsFacturationCatalogue.EditerDefinitif)).CreerAsync(new FactureSaisie(), false));
        Assert.IsNotType<AccesRefuseException>(creation);
    }

    // Copie et avoir, création et modification toutes deux refusées : c'est la création qui est contrôlée d'abord (avant toute lecture)
    [Fact]
    public async Task Copier_sans_aucun_des_deux_droits_refuse_d_abord_la_creation()
    {
        Assert.Equal(RefusCreer, (await RefusAsync(() => Saisie(Droits(Interdit(2, 3))).CopierAsync(1, Jour))).Message);
        Assert.Equal(RefusCreer, (await RefusAsync(() => Saisie(Droits(Interdit(2, 3))).CreerAvoirAsync(1, Jour))).Message);
    }

    // ---------- Saisie des factures (FAC150) ----------
    // Rang 2 : créer ; 3 : modifier ; 4 : supprimer ; Total : les trois. Seule l'action du rang est refusée.
    [Theory]
    [InlineData(2, true, false, false)]
    [InlineData(3, false, true, false)]
    [InlineData(4, false, false, true)]
    [InlineData(1, true, true, true)]
    public async Task FAC150_chaque_option_refuse_son_action(int rang, bool creer, bool modifier, bool supprimer)
    {
        var droits = Droits(Interdit(rang));
        var service = Saisie(droits);

        if (creer) Assert.Equal(RefusCreer, (await RefusAsync(() => service.ChercherBlsAsync(new CleFacturation()))).Message);
        else Assert.Single((await service.ChercherBlsAsync(new CleFacturation())).Erreurs);   // droit passé : erreur de la clé
        if (modifier) Assert.Equal(RefusModifier, (await RefusAsync(() => service.OuvrirAsync(1, Jour))).Message);
        if (supprimer) Assert.Equal(RefusSupprimer, (await RefusAsync(() => service.SupprimerAsync(1, Jour))).Message);

        var permis = await droits.DroitsAsync([DroitsFacturationCatalogue.Creer, DroitsFacturationCatalogue.Modifier, DroitsFacturationCatalogue.Supprimer]);
        Assert.Equal(!creer, permis.Contains(DroitsFacturationCatalogue.Creer));
        Assert.Equal(!modifier, permis.Contains(DroitsFacturationCatalogue.Modifier));
        Assert.Equal(!supprimer, permis.Contains(DroitsFacturationCatalogue.Supprimer));
    }

    // Copie et avoir : création, accès à la facture, puis modification (la copie s'ouvre en modification).
    // Ce test et le suivant atteignent le second droit parce que la facture 1 du 01/01/2026 n'existe pas et qu'une facture
    // introuvable est tenue pour accessible (comportement conservé, signalé à David) : si cela change, les adapter.
    [FactDb2]
    public async Task Copier_une_facture_exige_creer_et_modifier()
    {
        var config = BaseDeTest.Configuration;
        // Création refusée : refus avant toute lecture
        Assert.Equal(RefusCreer, (await RefusAsync(() => Saisie(Droits(Interdit(2)), config).CopierAsync(1, Jour))).Message);
        Assert.Equal(RefusCreer, (await RefusAsync(() => Saisie(Droits(Interdit(2)), config).CreerAvoirAsync(1, Jour))).Message);

        // Création permise, modification refusée : refus de la modification, avant la copie
        var droits = Droits(Interdit(3));
        Assert.Equal(RefusModifier, (await RefusAsync(() => Saisie(droits, config).CopierAsync(1, Jour))).Message);
        Assert.Equal(RefusModifier, (await RefusAsync(() => Saisie(Droits(Interdit(3)), config).CreerAvoirAsync(1, Jour))).Message);

        // Même chose par les codes de droit : seule la modification refusée
        Assert.Equal(RefusModifier, (await RefusAsync(() =>
            Saisie(new DroitsRefuses(DroitsFacturationCatalogue.Modifier), config).CopierAsync(1, Jour))).Message);
        Assert.Equal(RefusCreer, (await RefusAsync(() =>
            Saisie(new DroitsRefuses(DroitsFacturationCatalogue.Creer), config).CreerAvoirAsync(1, Jour))).Message);
    }

    // Remettre « à éditer » : modification (FAC150), accès, puis édition définitive (FAC200) avec le message de l'annulation
    [FactDb2]
    public async Task Remettre_a_editer_exige_modifier_puis_editer_en_definitif()
    {
        var config = BaseDeTest.Configuration;
        Assert.Equal(RefusModifier, (await RefusAsync(() => Saisie(Droits(Interdit(3)), config).RemettreAEditerAsync(1, Jour))).Message);

        var droits = Droits(parProgramme: new Dictionary<string, IReadOnlyList<string>?> { ["FAC200"] = Interdit(1) });
        Assert.Equal(RefusAnnulation, (await RefusAsync(() => Saisie(droits, config).RemettreAEditerAsync(1, Jour))).Message);
        Assert.Equal(["FAC150", "FAC200"], droits.ProgrammesLus);
    }

    // ---------- Compteurs (FAC040) ----------
    [Fact]
    public async Task Creer_un_compteur_refuse_par_le_total_ou_la_creation()
    {
        foreach (var rang in new[] { 1, 2 })
            Assert.Equal(RefusCompteurs, (await RefusAsync(() => Compteurs(Droits(Interdit(rang))).CreerAsync(2026, 0, 0))).Message);

        // Autre option (modification) : le droit passe, le n° proposé est contrôlé
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => Compteurs(Droits(Interdit(3))).CreerAsync(2026, 0, 0));
        Assert.Equal("Le premier n° de facture va de 1 à 999 999.", e.Message);
    }

    // ---------- Envoi automatique (PCFACAUTO) ----------
    [Fact]
    public async Task Envoi_automatique_refuse_par_le_total_de_PCFACAUTO()
    {
        var droits = Droits(Interdit(1));
        Assert.Equal(RefusEnvoiAuto, (await RefusAsync(() => Envoi(droits).PreparerAutoAsync(EnvoiInvalide))).Message);
        Assert.Equal(RefusEnvoiAuto, (await RefusAsync(() => Envoi(droits).EnvoyerAutoAsync(EnvoiInvalide))).Message);
        Assert.Equal(["PCFACAUTO", "PCFACAUTO"], droits.ProgrammesLus);   // une lecture par lancement, avant la boucle des clients

        // Autres options : le droit passe, les critères sont contrôlés
        var lot = await Envoi(Droits(Interdit(2, 3, 4, 5, 6, 7, 8))).PreparerAutoAsync(EnvoiInvalide);
        Assert.Equal("Période : le début est après la fin.", Assert.Single(lot.Erreurs).Message);
    }

    // ---------- Messages ----------
    [Fact]
    public async Task Chaque_refus_garde_son_message()
    {
        var tout = Interdit(1);
        Assert.Equal(RefusEdition, (await RefusAsync(() => Edition(Droits(tout)).EditerDefinitivementAsync(1, Jour))).Message);
        Assert.Equal(RefusFacturationAuto, (await RefusAsync(() => FacturationAuto(Droits(tout)).SimulerAsync(new CriteresFacturationAuto()))).Message);
        Assert.Equal(RefusComptabilisation, (await RefusAsync(() => Comptabilisation(Droits(tout)).PreparerAsync(CriteresVides))).Message);
        Assert.Equal(RefusCompteurs, (await RefusAsync(() => Compteurs(Droits(tout)).CreerAsync(2026, 0, 1))).Message);
        Assert.Equal(RefusCreer, (await RefusAsync(() => Saisie(Droits(tout)).ChercherBlsAsync(new CleFacturation()))).Message);
        Assert.Equal(RefusModifier, (await RefusAsync(() => Saisie(Droits(tout)).OuvrirAsync(1, Jour))).Message);
        Assert.Equal(RefusSupprimer, (await RefusAsync(() => Saisie(Droits(tout)).SupprimerAsync(1, Jour))).Message);
        Assert.Equal(RefusEnvoiAuto, (await RefusAsync(() => Envoi(Droits(tout)).PreparerAutoAsync(EnvoiInvalide))).Message);

        // Création permise, édition définitive refusée : message de l'édition (avant toute lecture)
        Assert.Equal(RefusEdition, (await RefusAsync(() =>
            Saisie(new DroitsRefuses(DroitsFacturationCatalogue.EditerDefinitif)).CreerAsync(new FactureSaisie(), true))).Message);
        // Annulation d'une édition : message propre, vérifié seulement sur la base (FactDb2, ignoré en CI) par
        // Remettre_a_editer_exige_modifier_puis_editer_en_definitif, l'accès à la facture passant par une lecture
    }

    // ---------- Sans paramétrage ----------
    [Fact]
    public async Task Sans_ligne_tout_est_permis()
    {
        var droits = Droits();   // aucune ligne PRT000P1 pour aucun programme
        foreach (var d in DroitsFacturationCatalogue.Tous) Assert.True(await droits.PeutAsync(d.Code), d.Code);

        Assert.IsNotType<AccesRefuseException>(await Assert.ThrowsAnyAsync<RegleMetierException>(() => Edition(droits).EditerDefinitivementAsync(1, Jour)));
        Assert.Single((await Comptabilisation(droits).PreparerAsync(CriteresVides)).Erreurs);
        Assert.IsNotType<AccesRefuseException>(await Assert.ThrowsAnyAsync<RegleMetierException>(() => Compteurs(droits).CreerAsync(2026, 0, 0)));
        Assert.Single((await Saisie(droits).ChercherBlsAsync(new CleFacturation())).Erreurs);
        Assert.Single((await Envoi(droits).PreparerAutoAsync(EnvoiInvalide)).Erreurs);
    }
}

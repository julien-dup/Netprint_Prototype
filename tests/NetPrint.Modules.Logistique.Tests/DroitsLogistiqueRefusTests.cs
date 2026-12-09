using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Logistique.Contrats;
using NetPrint.Modules.Logistique.Donnees;
using NetPrint.Modules.Logistique.Services;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Logistique.Tests;

// Refus de droit des services des OPR et des pré-BL, sans base : le refus tombe avant toute lecture des données.
// Chaque refus est une AccesRefuseException (403 dans les API) avec le message d'avant la conversion, mot pour mot ;
// l'accès est contrôlé avant le droit de l'action.
public class DroitsLogistiqueRefusTests
{
    private const string A = DroitsLogistiqueCatalogue.AccederOpr;
    private static readonly IConfiguration SansBase = new ConfigurationBuilder().Build();

    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() => Task.FromResult(new UtilisateurConnecte("DLP", 8, "TEST", 411000));
    }

    private static OprService Opr(params string[] refuses) => new(new OprDb2(SansBase), new Utilisateur(), new DroitsRefuses(refuses));
    private static EditionOprService EditionOpr(params string[] refuses) => new(new OprDb2(SansBase), new Utilisateur(), new DroitsRefuses(refuses));
    private static LivraisonOprService Livraison(params string[] refuses) =>
        new(new OprDb2(SansBase), new SaisieBlDb2(SansBase), new Utilisateur(), new DroitsRefuses(refuses));
    private static PreBlService PreBl(params string[] refuses) =>
        new(new PreBlDb2(SansBase), new SaisieBlDb2(SansBase), new Utilisateur(), new DroitsRefuses(refuses));
    private static SaisiePreBlService SaisiePreBl(params string[] refuses) =>
        new(new PreBlDb2(SansBase), new SaisieBlDb2(SansBase), new Utilisateur(), new DroitsRefuses(refuses));

    private static async Task RefusAsync(string message, Func<Task> action) =>
        Assert.Equal(message, (await Assert.ThrowsAsync<AccesRefuseException>(action)).Message);

    [Fact]
    public async Task Les_OPR_refusent_avec_le_message_d_avant()
    {
        const string acces = "Vous n'êtes pas autorisé à la gestion des OPR.";
        await RefusAsync(acces, () => Opr(A).RechercherAsync(new CriteresOpr()));
        await RefusAsync(acces, () => Opr(A).LireAsync(1));
        // Sans l'accès, c'est le refus d'accès qui parle, même si le droit de l'action est refusé aussi
        await RefusAsync(acces, () => Opr(A, DroitsLogistiqueCatalogue.SupprimerOpr).SupprimerAsync(1));
        await RefusAsync("Vous n'êtes pas autorisé à créer des OPR.", () => Opr(DroitsLogistiqueCatalogue.CreerOpr).CreerAsync([]));
        await RefusAsync("Vous n'êtes pas autorisé à créer des OPR.", () => Opr(DroitsLogistiqueCatalogue.CreerOpr).AjouterAsync(1, []));
        await RefusAsync("Vous ne pouvez pas supprimer les OPR.", () => Opr(DroitsLogistiqueCatalogue.SupprimerOpr).SupprimerAsync(1));
        await RefusAsync("Vous ne pouvez pas supprimer les OPR.", () => Opr(DroitsLogistiqueCatalogue.SupprimerOpr).SupprimerElementAsync(1, 1, "A"));

        Assert.Equal(new DroitsOpr(false, false, false, false, false), await Opr(A).DroitsAsync());
        Assert.Equal(new DroitsOpr(true, true, false, true, false),
            await Opr(DroitsLogistiqueCatalogue.ModifierOpr, DroitsLogistiqueCatalogue.EditerOpr).DroitsAsync());
    }

    [Fact]
    public async Task L_edition_et_la_livraison_des_OPR_refusent_avec_le_message_d_avant()
    {
        await RefusAsync("Vous n'êtes pas autorisé à la gestion des OPR.", () => EditionOpr(A).EditerAsync(1, false));
        await RefusAsync("Vous n'êtes pas autorisé à éditer les OPR.", () => EditionOpr(DroitsLogistiqueCatalogue.EditerOpr).EditerAsync(1, false));
        await RefusAsync("Vous n'êtes pas autorisé à la gestion des OPR.", () => Livraison(A).SituationAsync(1));
    }

    [Fact]
    public async Task Les_pre_BL_refusent_d_apres_les_droits_des_OPR()
    {
        const string acces = "Vous n'êtes pas autorisé à la gestion des pré-BL (droits des OPR).";
        await RefusAsync(acces, () => PreBl(A).RechercherAsync(new CriteresPreBl()));
        await RefusAsync(acces, () => PreBl(A).LireAsync(1));
        await RefusAsync("Vous ne pouvez pas transformer les pré-BL en BL (droit de modification des OPR).",
            () => PreBl(DroitsLogistiqueCatalogue.ModifierOpr).TransformerAsync(1));
        await RefusAsync(acces, () => SaisiePreBl(A).NouveauAsync(411100, 20, 0));
        await RefusAsync("Vous ne pouvez pas créer les pré-BL (droits des OPR).", () => SaisiePreBl(DroitsLogistiqueCatalogue.CreerOpr).NouveauAsync(411100, 20, 0));
        await RefusAsync("Vous ne pouvez pas modifier les pré-BL (droits des OPR).", () => SaisiePreBl(DroitsLogistiqueCatalogue.ModifierOpr).OuvrirAsync(1));
        await RefusAsync("Vous ne pouvez pas supprimer les pré-BL (droits des OPR).", () => SaisiePreBl(DroitsLogistiqueCatalogue.SupprimerOpr).SupprimerAsync(1));
    }
}

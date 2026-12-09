using Microsoft.Playwright;

namespace NetPrint.Parcours;

// Connexions Microsoft (/administration/connexions, spec 2026-12-04, § 5.5). Droit PRTENTRA à refus par défaut :
//   - profil sans ligne PRTENTRA (cas ordinaire du mode démo) : le parcours vérifie le message de refus, et rien d'autre ;
//   - profil autorisé : écran vide à l'ouverture (charte), puis, seulement avec NETPRINT_PARCOURS_ECRITURE=1, ajout d'une
//     correspondance d'essai (organisation et utilisateur fictifs de CorrespondancesEntraDb2Tests), recherche, suppression.
//     L'organisation fictive reste dans PRTENTT (l'écran ne supprime pas d'organisation) : identifiant inventé, sans risque.
[Collection(CollectionNavigateur.Nom)]
public class AdministrationEntraTests(Navigateur navigateur)
{
    private const string Tenant = "00000000-0000-0000-0000-00000000e2e2";
    private const string Objet = "00000000-0000-0000-0000-00000000e2e3";

    [FactParcoursDemo]
    public async Task Ajouter_retrouver_et_supprimer_une_correspondance()
    {
        await using var ecran = await navigateur.OuvrirAsync();
        await ecran.AllerAsync("/administration/connexions");
        var page = ecran.Page;
        var zone = page.Locator(".page-connexions-entra");
        // L'écran affiche « Vérification des droits… » le temps de lire PRTENTRA : attendre le refus ou les onglets
        await zone.Locator("p.erreur[role=alert], nav.onglets").First.WaitForAsync();

        var refus = zone.Locator("p.erreur", new() { HasText = "Accès refusé" });
        if (await refus.CountAsync() > 0)
        {
            // Pas de ligne PRTENTRA pour ce profil : refus par défaut, rien d'autre n'est affiché
            Assert.Equal(0, await zone.Locator("table.grille").CountAsync());
            Assert.Empty(ecran.Incidents);
            return;
        }

        // Rien n'est chargé à l'ouverture : pas de grille avant la recherche
        Assert.Equal(0, await zone.Locator("table.grille").CountAsync());
        Assert.Empty(await ecran.DefautsAsync());
        if (Environment.GetEnvironmentVariable("NETPRINT_PARCOURS_ECRITURE") != "1") return;

        // Organisation fictive (ajoutée si absente)
        await ecran.AgirAsync(() => zone.Locator("nav.onglets button", new() { HasText = "Organisations" }).ClickAsync());
        if (await zone.Locator("table.grille td", new() { HasText = Tenant }).CountAsync() == 0)
        {
            await zone.Locator("label", new() { HasText = "Identifiant (tenant)" }).Locator("input").FillAsync(Tenant);
            await zone.Locator("label", new() { HasText = "Nom" }).Locator("input").FillAsync("Organisation d'essai (parcours)");
            await ecran.AgirAsync(() => zone.Locator("button", new() { HasText = "Ajouter" }).ClickAsync());
            Assert.Equal(1, await zone.Locator("table.grille td", new() { HasText = Tenant }).CountAsync());
        }

        // Ajout de la correspondance, saisie de l'objectId (pas d'annuaire en mode démo)
        await ecran.AgirAsync(() => zone.Locator("nav.onglets button", new() { HasText = "Correspondances" }).ClickAsync());
        await ecran.AgirAsync(() => zone.Locator("fieldset.barre-outils button", new() { HasText = "Ajouter" }).ClickAsync());
        var ajout = zone.Locator(".panneau-ajout");
        var manuel = ajout.Locator("button", new() { HasText = "Saisir l'objectId" });
        if (await manuel.CountAsync() > 0) await ecran.AgirAsync(() => manuel.ClickAsync());
        await ajout.Locator("label", new() { HasText = "Organisation" }).Locator("select").SelectOptionAsync(Tenant);
        await ajout.Locator("label", new() { HasText = "objectId" }).Locator("input").FillAsync(Objet.ToUpperInvariant());
        await ajout.Locator("label", new() { HasText = "Nom" }).Locator("input").FillAsync("Parcours essai");
        await ajout.Locator("label", new() { HasText = "Société" }).Locator("input").FillAsync(Environnement.Societe);
        await ajout.Locator("label", new() { HasText = "Profil" }).Locator("input").FillAsync(Environnement.Profil);
        await ecran.AgirAsync(() => ajout.Locator("button", new() { HasText = "Enregistrer" }).ClickAsync());
        Assert.Equal(0, await zone.Locator("p.erreur").CountAsync());

        // Recherche par l'organisation : la ligne est là, GUID en minuscules
        var criteres = zone.Locator("form.criteres-connexions");
        await criteres.Locator("select").SelectOptionAsync(Tenant);
        await ecran.AgirAsync(() => criteres.Locator("button[type=submit]").ClickAsync());
        var ligne = zone.Locator("table.grille-connexions tbody tr", new() { HasText = Objet });
        Assert.Equal(1, await ligne.CountAsync());

        // Suppression, confirmée dans l'écran
        await ecran.AgirAsync(() => ligne.ClickAsync());
        await ecran.AgirAsync(() => zone.Locator("fieldset.barre-outils button", new() { HasText = "Supprimer" }).ClickAsync());
        await ecran.AgirAsync(() => zone.Locator("button", new() { HasText = "Confirmer la suppression" }).ClickAsync());
        await ecran.AgirAsync(() => criteres.Locator("button[type=submit]").ClickAsync());
        Assert.Equal(0, await zone.Locator("table.grille-connexions tbody tr", new() { HasText = Objet }).CountAsync());
        Assert.Empty(ecran.Incidents);
    }
}

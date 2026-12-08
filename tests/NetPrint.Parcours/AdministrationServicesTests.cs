using Microsoft.Playwright;

namespace NetPrint.Parcours;

// Administration › Services et droits (/administration/services, conception 2026-12-08, § 5.2 et 5.8), en lecture seule.
// Même droit que les utilisateurs (« administration.utilisateurs », à refus par défaut) :
//   - profil sans ce droit : le parcours vérifie le message de refus, et rien d'autre ;
//   - profil autorisé : rien n'est chargé à l'ouverture (charte) ; la recherche liste les services repris et annonce les
//     sociétés administrées ; ouvrir une ligne montre la grille droits × niveaux (un rond par niveau) et les membres.
//     Le parcours ne fait que lire.
[Collection(CollectionNavigateur.Nom)]
public class AdministrationServicesTests(Navigateur navigateur)
{
    [FactParcoursDemo]
    public async Task Chercher_un_service_et_lire_ses_droits_par_niveau()
    {
        await using var ecran = await navigateur.OuvrirAsync();
        await ecran.AllerAsync("/administration/services");
        var page = ecran.Page;
        var zone = page.Locator(".page-admin-services");
        await zone.Locator("p.erreur[role=alert], form.ligne-champs").First.WaitForAsync();

        if (await zone.Locator("p.erreur", new() { HasText = "Accès refusé" }).CountAsync() > 0)
        {
            Assert.Equal(0, await zone.Locator("table.grille").CountAsync());
            Assert.Empty(ecran.Incidents);
            return;
        }

        // Rien n'est chargé à l'ouverture : pas de grille avant la recherche
        Assert.Equal(0, await zone.Locator("table.grille").CountAsync());
        Assert.Empty(await ecran.DefautsAsync());

        await ecran.AgirAsync(() => zone.Locator("form button[type=submit]").ClickAsync());
        Assert.Contains("Vous administrez", await zone.Locator("p.perimetre").InnerTextAsync());
        var lignes = zone.Locator(".grille-services tbody tr:not(.ligne-vide):has(td):visible");
        if (await lignes.CountAsync() == 0) return;   // tables DRT* vides sur cette base : rien de plus à lire

        // Fiche du premier : tout le catalogue, trois ronds par droit (membre, chef de service, direction)
        await ecran.AgirAsync(() => lignes.First.ClickAsync());
        var fiche = zone.Locator(".fiche-service");
        await fiche.WaitForAsync();
        var droits = fiche.Locator(".grille-droits-service tbody tr:not(.ligne-vide)");
        var nombre = await droits.CountAsync();
        Assert.True(nombre > 0, "Aucun droit du catalogue affiché.");
        Assert.Equal(3 * nombre, await fiche.Locator(".grille-droits-service tbody .rond").CountAsync());
        // Un rond clair (hérité) n'est jamais à gauche du rond plein de sa ligne, et jamais sur une ligne sans rond plein
        var pleins = await fiche.Locator(".grille-droits-service tbody .rond.plein").CountAsync();
        Assert.Equal(0, await fiche.Locator(".grille-droits-service tbody tr:not(:has(.rond.plein)) .rond.herite").CountAsync());
        Assert.Equal(0, await fiche.Locator(".grille-droits-service tbody td:has(.rond.herite) ~ td .rond.plein").CountAsync());
        Assert.Equal(0, await fiche.Locator(".grille-droits-service tbody td:has(.rond.plein) ~ td .rond:not(.herite)").CountAsync());

        // « Seulement les droits donnés » : autant de lignes que de ronds pleins (un par droit donné)
        await fiche.Locator("label.champ-ligne input[type=checkbox]").CheckAsync();
        if (pleins > 0) await Assertions.Expect(droits).ToHaveCountAsync(pleins);
        Assert.Equal(1, await fiche.Locator(".grille-membres").CountAsync());
        Assert.Empty(ecran.Incidents);
    }
}

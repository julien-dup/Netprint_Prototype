using Microsoft.Playwright;

namespace NetPrint.Parcours;

// Administration › Utilisateurs et droits (/administration/utilisateurs, conception 2026-12-08, § 5.8), en lecture seule.
// Droit « administration.utilisateurs », à refus par défaut (en position Ancien : ligne PRTENTRA du profil) :
//   - profil sans ce droit (cas ordinaire du mode démo) : le parcours vérifie le message de refus, et rien d'autre ;
//   - profil autorisé : rien n'est chargé à l'ouverture (charte) ; la recherche liste les utilisateurs repris ; ouvrir une
//     ligne montre la fiche, ses sociétés et ses droits résultants. Le parcours ne fait que lire.
[Collection(CollectionNavigateur.Nom)]
public class AdministrationUtilisateursTests(Navigateur navigateur)
{
    [FactParcoursDemo]
    public async Task Chercher_un_utilisateur_et_lire_ses_droits_resultants()
    {
        await using var ecran = await navigateur.OuvrirAsync();
        await ecran.AllerAsync("/administration/utilisateurs");
        var page = ecran.Page;
        var zone = page.Locator(".page-admin-droits");
        // « Vérification des droits… » le temps de lire le droit : attendre le refus ou le formulaire de recherche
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

        // Recherche sans critère : tous les utilisateurs actifs repris
        await ecran.AgirAsync(() => zone.Locator("form button[type=submit]").ClickAsync());
        // La liste est virtualisée : ses lignes d'espacement (aria-hidden) ne sont pas des utilisateurs
        var lignes = zone.Locator(".grille-utilisateurs tbody tr:not(.ligne-vide):not([aria-hidden])");
        if (await lignes.CountAsync() == 0) return;   // tables DRT* vides sur cette base : rien de plus à lire

        // Fiche du premier : une société choisie, des droits résultants, chacun avec son origine
        await ecran.AgirAsync(() => lignes.First.ClickAsync());
        var fiche = zone.Locator(".fiche-utilisateur");
        await fiche.WaitForAsync();
        if (await fiche.Locator(".choix-societe button").CountAsync() > 0)
        {
            Assert.Equal(1, await fiche.Locator(".choix-societe button.actif").CountAsync());
            var droits = fiche.Locator(".grille-droits tbody tr");
            Assert.True(await droits.CountAsync() > 0, "Aucun droit résultant affiché.");
            Assert.Equal(await droits.CountAsync(), await fiche.Locator(".grille-droits td.origine:not(:empty)").CountAsync());
        }
        Assert.Empty(ecran.Incidents);
    }
}

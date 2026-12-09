using Microsoft.Playwright;

namespace NetPrint.Parcours;

// Administration › Services et droits (/administration/services, conception 2026-12-08, § 5.2 et 5.8).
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
        Assert.Equal(3 * nombre, await fiche.Locator(".grille-droits-service tbody .rond").CountAsync());   // span en lecture seule, button sinon
        // Les droits du serveur MCP se donnent ici comme les autres (neuf droits du groupe « MCP »)
        Assert.Equal(9, await droits.Filter(new() { HasText = "MCP : " }).CountAsync());
        // Un rond clair (hérité) n'est jamais à gauche du rond plein de sa ligne, et jamais sur une ligne sans rond plein
        var pleins = await fiche.Locator(".grille-droits-service tbody .rond.plein").CountAsync();
        Assert.Equal(0, await fiche.Locator(".grille-droits-service tbody tr:not(:has(.rond.plein)) .rond.herite").CountAsync());
        Assert.Equal(0, await fiche.Locator(".grille-droits-service tbody td:has(.rond.herite) ~ td .rond.plein").CountAsync());
        Assert.Equal(0, await fiche.Locator(".grille-droits-service tbody td:has(.rond.plein) ~ td .rond:not(.herite)").CountAsync());

        // « Seulement les droits donnés » : autant de lignes que de ronds pleins (un par droit donné)
        await fiche.Locator("input.filtre-donnes").CheckAsync();
        if (pleins > 0) await Assertions.Expect(droits).ToHaveCountAsync(pleins);
        Assert.Equal(1, await fiche.Locator(".grille-membres").CountAsync());
        Assert.Empty(ecran.Incidents);
    }

    // Modification d'un service : réservée à qui administre toutes les sociétés du serveur. Le parcours retouche le brouillon
    // (un rond, le nom), puis ANNULE : il n'enregistre jamais (le premier enregistrement fermerait la reprise sur la base
    // d'essai). Administrateur d'une partie des sociétés : la fiche est en lecture seule et le dit.
    [FactParcoursDemo]
    public async Task Retoucher_un_service_puis_annuler()
    {
        await using var ecran = await navigateur.OuvrirAsync();
        await ecran.AllerAsync("/administration/services");
        var page = ecran.Page;
        var zone = page.Locator(".page-admin-services");
        await zone.Locator("p.erreur[role=alert], form.ligne-champs").First.WaitForAsync();
        if (await zone.Locator("p.erreur", new() { HasText = "Accès refusé" }).CountAsync() > 0) return;

        await ecran.AgirAsync(() => zone.Locator("form button[type=submit]").First.ClickAsync());
        var lignes = zone.Locator(".grille-services tbody tr:not(.ligne-vide):has(td):visible");
        if (await lignes.CountAsync() == 0) return;
        await ecran.AgirAsync(() => lignes.First.ClickAsync());
        var fiche = zone.Locator(".fiche-service");
        await fiche.WaitForAsync();

        if (await fiche.Locator(".actions-reglage").CountAsync() == 0)
        {
            // Lecture seule : dit pourquoi, aucun rond cliquable, pas de création
            await Assertions.Expect(fiche.Locator("p.lecture-seule")).ToContainTextAsync("toutes les sociétés");
            Assert.Equal(0, await fiche.Locator("button.rond").CountAsync());
            Assert.Equal(0, await zone.Locator("form.nouveau-service").CountAsync());
            Assert.Empty(ecran.Incidents);
            return;
        }

        var enregistrer = fiche.Locator(".actions-reglage button.bouton-principal");
        var annuler = fiche.Locator(".actions-reglage button.annuler-modifications");
        await Assertions.Expect(enregistrer).ToBeDisabledAsync();
        Assert.Equal(1, await zone.Locator("form.nouveau-service").CountAsync());

        // Premier droit de la grille : cliquer « direction » le donne (ou le remonte) à ce niveau ; la ligne est marquée
        var ligne = fiche.Locator(".grille-droits-service tbody tr:not(.ligne-vide)").First;
        var direction = ligne.Locator("button.rond").Nth(2);
        var dejaDirection = await ligne.Locator("button.rond.plein").CountAsync() == 1 && (await direction.GetAttributeAsync("class"))!.Contains("plein");
        await direction.ClickAsync();
        await Assertions.Expect(fiche.Locator(".non-enregistre")).ToHaveCountAsync(1);
        await Assertions.Expect(ligne).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("modifie"));
        await Assertions.Expect(enregistrer).ToBeEnabledAsync();
        if (!dejaDirection)
        {
            // Donné à partir de la direction : un seul rond plein, le dernier ; rien d'hérité à gauche
            await Assertions.Expect(ligne.Locator("button.rond.plein")).ToHaveCountAsync(1);
            await Assertions.Expect(direction).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("plein"));
            await Assertions.Expect(ligne.Locator("button.rond.herite")).ToHaveCountAsync(0);
            // Cliquer « membre » : donné dès membre, hérité aux deux niveaux au-dessus
            await ligne.Locator("button.rond").First.ClickAsync();
            await Assertions.Expect(ligne.Locator("button.rond.herite")).ToHaveCountAsync(2);
        }

        // Le nom aussi se retouche
        var nom = fiche.Locator("input.nom-service");
        var avant = await nom.InputValueAsync();
        await nom.FillAsync(avant + " (essai)");

        // Ouvrir un autre service (le suivant s'il y en a un) avec un brouillon non enregistré : confirmation, « Continuer la
        // saisie » garde tout
        await lignes.Nth(await lignes.CountAsync() > 1 ? 1 : 0).ClickAsync();
        var confirmation = zone.Locator(".confirmation");
        await Assertions.Expect(confirmation).ToHaveCountAsync(1);
        await confirmation.Locator("button.bouton-principal").ClickAsync();
        await Assertions.Expect(confirmation).ToHaveCountAsync(0);
        Assert.Equal(avant + " (essai)", await nom.InputValueAsync());

        // Annuler : le brouillon revient à ce qui est enregistré
        await annuler.ClickAsync();
        await Assertions.Expect(fiche.Locator(".non-enregistre")).ToHaveCountAsync(0);
        await Assertions.Expect(fiche.Locator(".grille-droits-service tbody tr.modifie")).ToHaveCountAsync(0);
        Assert.Equal(avant, await nom.InputValueAsync());
        await Assertions.Expect(enregistrer).ToBeDisabledAsync();
        Assert.Empty(ecran.Incidents);
    }

    // Copie et suppression d'un service : réservées à qui administre toutes les sociétés du serveur. Le parcours ouvre le
    // champ de la copie et la confirmation de suppression, puis ANNULE les deux : il ne crée ni ne supprime jamais rien.
    [FactParcoursDemo]
    public async Task Demander_la_copie_et_la_suppression_d_un_service_puis_annuler()
    {
        await using var ecran = await navigateur.OuvrirAsync();
        await ecran.AllerAsync("/administration/services");
        var page = ecran.Page;
        var zone = page.Locator(".page-admin-services");
        await zone.Locator("p.erreur[role=alert], form.ligne-champs").First.WaitForAsync();
        if (await zone.Locator("p.erreur", new() { HasText = "Accès refusé" }).CountAsync() > 0) return;

        await ecran.AgirAsync(() => zone.Locator("form button[type=submit]").First.ClickAsync());
        var lignes = zone.Locator(".grille-services tbody tr:not(.ligne-vide):has(td):visible");
        var services = await lignes.CountAsync();
        if (services == 0) return;
        await ecran.AgirAsync(() => lignes.First.ClickAsync());
        var fiche = zone.Locator(".fiche-service");
        await fiche.WaitForAsync();

        if (await fiche.Locator(".actions-reglage").CountAsync() == 0)
        {
            // Lecture seule : ni copie ni suppression proposées
            Assert.Equal(0, await fiche.Locator("button.dupliquer-service, button.supprimer-service").CountAsync());
            Assert.Empty(ecran.Incidents);
            return;
        }

        var dupliquer = fiche.Locator("button.dupliquer-service");
        var supprimer = fiche.Locator("button.supprimer-service");
        var nom = await fiche.Locator("input.nom-service").InputValueAsync();

        // Dupliquer… : le nom de la copie est proposé ; Annuler referme le champ
        await dupliquer.ClickAsync();
        var copie = fiche.Locator("form.copie-service");
        await Assertions.Expect(copie.Locator("input.nom-copie")).ToHaveValueAsync(new System.Text.RegularExpressions.Regex(@" \(copie\)$"));
        Assert.StartsWith(nom.Trim()[..Math.Min(nom.Trim().Length, 20)], await copie.Locator("input.nom-copie").InputValueAsync());
        await copie.Locator("button.annuler-copie").ClickAsync();
        await Assertions.Expect(copie).ToHaveCountAsync(0);

        // Supprimer… : la confirmation nomme le service et dit ce que perdent ses membres ; Annuler la retire
        await supprimer.ClickAsync();
        var confirmation = zone.Locator(".confirmation-suppression");
        await Assertions.Expect(confirmation).ToContainTextAsync("Supprimer le service " + nom.Trim());
        await Assertions.Expect(confirmation).ToContainTextAsync("ne se rétablit pas");
        // Un service qui a des membres : l'alerte dit qu'ils perdent ses droits, et propose de les réaffecter à un autre service
        var reaffecter = confirmation.Locator("select.reaffecter-a");
        if (await reaffecter.CountAsync() > 0)
        {
            await Assertions.Expect(confirmation).ToContainTextAsync("perdent les droits");
            var autres = reaffecter.Locator("option:not([value=''])");
            Assert.Equal(services - 1, await autres.CountAsync());   // tous les autres services, jamais celui qu'on supprime
            if (services > 1)
            {
                await reaffecter.SelectOptionAsync(new SelectOptionValue { Index = 1 });
                await Assertions.Expect(confirmation).ToContainTextAsync("passent au service choisi");
            }
        }
        else
        {
            await Assertions.Expect(confirmation).ToContainTextAsync("aucun membre");
        }
        await confirmation.Locator("button.annuler-suppression").ClickAsync();
        await Assertions.Expect(confirmation).ToHaveCountAsync(0);

        // Un brouillon non enregistré : ni copie ni suppression tant qu'il n'est pas enregistré ou annulé
        await fiche.Locator("input.nom-service").FillAsync(nom + " (essai)");
        await Assertions.Expect(dupliquer).ToBeDisabledAsync();
        await Assertions.Expect(supprimer).ToBeDisabledAsync();
        await fiche.Locator(".actions-reglage button.annuler-modifications").ClickAsync();
        await Assertions.Expect(dupliquer).ToBeEnabledAsync();

        // Rien n'a été créé ni supprimé
        await Assertions.Expect(lignes).ToHaveCountAsync(services);
        Assert.Empty(ecran.Incidents);
    }
}

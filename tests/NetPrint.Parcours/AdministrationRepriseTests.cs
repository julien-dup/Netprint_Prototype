using Microsoft.Playwright;

namespace NetPrint.Parcours;

// Administration › Reprise de l'ancien système (/administration/reprise, conception 2026-12-08, § 5.8 et 5.9).
// Même droit que le reste de l'espace (« administration.utilisateurs », à refus par défaut) :
//   - profil sans ce droit : le parcours vérifie le message de refus, et rien d'autre ;
//   - profil autorisé : rien n'est lu à l'ouverture ; « Lire l'état » montre si la reprise est faite, rejouable ou fermée,
//     et ses compteurs ; qui n'administre pas tout le serveur n'a ni « Simuler » ni « Rejouer », et l'écran dit pourquoi ;
//   - qui administre tout le serveur : « Simuler » (lecture seule, une vingtaine de secondes) montre écarts et constats ;
//     « Rejouer la reprise… » demande confirmation, et le parcours ANNULE : il ne rejoue jamais ;
//   - reprise qui ne se rejoue plus (droits administrés dans NetPrint, ou position « Nouveau ») : « Forcer la reprise… »
//     avertit de ce qui sera perdu et gardé, et le parcours ANNULE : il ne force jamais.
[Collection(CollectionNavigateur.Nom)]
public class AdministrationRepriseTests(Navigateur navigateur)
{
    [FactParcoursDemo]
    public async Task Lire_l_etat_de_la_reprise_et_la_simuler()
    {
        await using var ecran = await navigateur.OuvrirAsync();
        await ecran.AllerAsync("/administration/reprise");
        var page = ecran.Page;
        var zone = page.Locator(".page-admin-reprise");
        await zone.Locator("p.erreur[role=alert], button.bouton-etat").First.WaitForAsync();

        Assert.Equal(0, await zone.Locator("p.erreur", new() { HasText = "Droits indisponibles" }).CountAsync());
        if (await zone.Locator("p.erreur", new() { HasText = "Accès refusé" }).CountAsync() > 0)
        {
            Assert.Equal(0, await zone.Locator("button.bouton-etat").CountAsync());
            Assert.Empty(ecran.Incidents);
            return;
        }

        // Rien n'est lu à l'ouverture
        Assert.Equal(0, await zone.Locator(".etat-reprise").CountAsync());
        Assert.Equal(0, await zone.Locator("table.grille").CountAsync());
        Assert.Empty(await ecran.DefautsAsync());

        await ecran.AgirAsync(() => zone.Locator("button.bouton-etat").ClickAsync());
        var etat = zone.Locator(".etat-reprise");
        await etat.WaitForAsync();
        Assert.Equal(1, await etat.Locator("h3 .badge").CountAsync());
        Assert.Equal(5, await etat.Locator(".compteurs dd").CountAsync());

        var simuler = zone.Locator("button.bouton-simuler");
        if (await simuler.CountAsync() == 0)
        {
            // Administrateur d'une partie des sociétés : ni simulation ni rejeu, et l'écran dit pourquoi
            await Assertions.Expect(zone.Locator("p.lecture-seule")).ToContainTextAsync("toutes les sociétés");
            Assert.Equal(0, await zone.Locator("button.bouton-rejouer").CountAsync());
            Assert.Empty(ecran.Incidents);
            return;
        }

        // Rejouer : confirmation dans l'écran, « Annuler » ne rejoue rien
        var rejouer = zone.Locator("button.bouton-rejouer");
        if (await rejouer.IsEnabledAsync())
        {
            await rejouer.ClickAsync();
            var confirmation = zone.Locator(".bandeau-admin .confirmation");   // dans le bandeau collant
            await Assertions.Expect(confirmation).ToContainTextAsync("Rejouer la reprise ?");
            await confirmation.Locator("button:not(.bouton-principal)").ClickAsync();
            await Assertions.Expect(confirmation).ToHaveCountAsync(0);
        }

        // Forcer : proposé seulement quand le rejeu simple est fermé ; l'avertissement dit ce qui est perdu, « Annuler » n'écrit rien
        var forcer = zone.Locator("button.bouton-forcer");
        Assert.Equal(await rejouer.IsEnabledAsync() ? 0 : 1, await forcer.CountAsync());
        if (await forcer.CountAsync() > 0)
        {
            await Assertions.Expect(etat.Locator("h3 .badge")).Not.ToHaveTextAsync("rejouable");   // « à forcer », ou « jamais faite » en position Nouveau
            await forcer.ClickAsync();
            var avertissement = zone.Locator(".bandeau-admin .confirmation-forcer");
            await Assertions.Expect(avertissement).ToContainTextAsync("Forcer la reprise ?");
            await Assertions.Expect(avertissement).ToContainTextAsync("Perdu pour eux");
            await Assertions.Expect(avertissement).ToContainTextAsync("Gardé");
            Assert.Equal(1, await avertissement.Locator("button.bouton-danger").CountAsync());
            await avertissement.Locator("button:not(.bouton-danger)").ClickAsync();
            await Assertions.Expect(avertissement).ToHaveCountAsync(0);
            Assert.Empty(await ecran.DefautsAsync());
        }

        // Simulation : lit tous les profils de l'ancien système, sans rien écrire
        await simuler.ClickAsync();
        var resultat = zone.Locator(".resultat-reprise");
        await resultat.WaitForAsync(new() { Timeout = 120_000 });
        await Assertions.Expect(resultat.Locator("h3")).ToContainTextAsync("Simulation");
        Assert.Equal(1, await resultat.Locator(".grille-ecarts").CountAsync());
        // Le choix d'une nature ne garde que ses constats
        var natures = resultat.Locator("select.choix-nature option");
        if (await natures.CountAsync() > 1)
        {
            var valeur = await natures.Nth(1).GetAttributeAsync("value");
            await resultat.Locator("select.choix-nature").SelectOptionAsync(valeur!);
            var lignes = resultat.Locator(".grille-constats tbody tr:not(.ligne-vide):has(td):visible");
            await Assertions.Expect(lignes.First).ToBeVisibleAsync();
            Assert.All(await lignes.Locator("td:first-child").AllInnerTextsAsync(), n => Assert.Equal(valeur, n.Trim()));
        }
        Assert.Empty(ecran.Incidents);
    }
}

using Microsoft.Playwright;

namespace NetPrint.Parcours;

// Administration › Journal des droits (/administration/journal, conception 2026-12-08, § 5.8 et 5.12), en lecture seule.
// Même droit que le reste de l'espace (« administration.utilisateurs », à refus par défaut) :
//   - profil sans ce droit : le parcours vérifie le message de refus, et rien d'autre ;
//   - profil autorisé : rien n'est chargé à l'ouverture (charte) ; la recherche sur une période large montre au moins la
//     reprise de l'ancien système, annonce le périmètre, et le texte filtre les lignes.
[Collection(CollectionNavigateur.Nom)]
public class AdministrationJournalTests(Navigateur navigateur)
{
    [FactParcoursDemo]
    public async Task Lire_le_journal_des_droits()
    {
        await using var ecran = await navigateur.OuvrirAsync();
        await ecran.AllerAsync("/administration/journal");
        var page = ecran.Page;
        var zone = page.Locator(".page-admin-journal");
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

        // Depuis toujours : la reprise y est forcément si les tables DRT* ont été remplies
        await zone.Locator("form input[type=date]").First.FillAsync("2000-01-01");
        await ecran.AgirAsync(() => zone.Locator("form button[type=submit]").ClickAsync());
        await zone.Locator("p.perimetre, p.erreur[role=alert]").First.WaitForAsync();
        Assert.Equal(0, await zone.Locator("p.erreur[role=alert]").CountAsync());
        Assert.Contains("Vous administrez", await zone.Locator("p.perimetre").InnerTextAsync());
        var lignes = zone.Locator(".grille-journal tbody tr:not(.ligne-vide):has(td):visible");
        if (await lignes.CountAsync() == 0) return;   // aucune reprise sur cette base : rien de plus à lire
        Assert.Equal(9, await zone.Locator(".grille-journal thead th").CountAsync());

        // Le texte filtre : « reprise » ne garde que des lignes de reprise ; un texte introuvable vide la grille
        await zone.Locator("form input:not([type=date])").FillAsync("Reprise de l");
        await ecran.AgirAsync(() => zone.Locator("form button[type=submit]").ClickAsync());
        if (await lignes.CountAsync() > 0)
            Assert.All(await lignes.Locator("td:nth-child(3)").AllInnerTextsAsync(), nature => Assert.Equal("Reprise", nature.Trim()));
        await zone.Locator("form input:not([type=date])").FillAsync("zzz-introuvable-zzz");
        await ecran.AgirAsync(() => zone.Locator("form button[type=submit]").ClickAsync());
        await Assertions.Expect(zone.Locator(".grille-journal tr.ligne-vide")).ToHaveCountAsync(1);
        Assert.Empty(ecran.Incidents);
    }
}

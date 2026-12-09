using Microsoft.Playwright;

namespace NetPrint.Parcours;

// Logistique : ordres de préparation, pré-BL palettes et bons de livraison. Depuis le 09/12/2026 leurs droits et le
// représentant imposé passent par le service unique de droits (IDroits) : ce parcours est la vérification du graphe
// d'injection réel. Chaque liste s'ouvre (les droits des OPR y sont lus pour griser les boutons), puis une recherche sur le
// client d'essai lit la portée de l'utilisateur. Lecture seule : rien n'est créé ni modifié.
[Collection(CollectionNavigateur.Nom)]
public class LogistiqueTests(Navigateur navigateur)
{
    [Theory]
    [InlineData("/logistique/opr", "OPR")]
    [InlineData("/logistique/prebl", "pré-BL")]
    [InlineData("/logistique/bl", "BL")]
    public async Task Une_liste_de_la_logistique_s_ouvre_et_cherche_avec_les_droits_de_l_utilisateur(string chemin, string quoi)
    {
        if (Environnement.Absent is not null) return;   // parcours non demandés (pas d'application à l'adresse NETPRINT_PARCOURS_URL)
        await using var ecran = await navigateur.OuvrirAsync();
        await ecran.AllerAsync(chemin);
        var page = ecran.Page;
        var criteres = page.Locator("form.panneau-criteres");
        await criteres.WaitForAsync();
        Assert.Empty(await ecran.DefautsAsync());

        // Profil à qui le module est refusé : l'écran le dit, et la recherche le redirait ; rien de plus à vérifier
        if (await page.Locator(".compteur .avertissement", new() { HasText = "pas autorisé" }).CountAsync() > 0) return;

        // Client d'essai de la société 8 (411100 / 20) : la recherche passe par la portée de l'utilisateur
        await criteres.Locator("input[title='Compte général']").FillAsync("411100");
        await criteres.Locator("input[title^='Compte client']").FillAsync("20");
        await ecran.AgirAsync(() => criteres.Locator("button[type=submit]").ClickAsync());

        // Un compte (même zéro) et pas d'erreur d'écran : la recherche a abouti
        await Assertions.Expect(page.Locator(".compteur strong").First).ToBeVisibleAsync();
        Assert.Equal(0, await page.Locator(".erreur-ecran").CountAsync());
        Assert.True(ecran.Incidents.Count == 0, $"Incident(s) sur la liste des {quoi} : " + string.Join(" | ", ecran.Incidents));
    }
}

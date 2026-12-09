using Microsoft.Playwright;

namespace NetPrint.Parcours;

// Administration › Utilisateurs et droits (/administration/utilisateurs, conception 2026-12-08, § 5.8).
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
        // Lignes de données seulement (LISEZMOI : ni lignes d'espacement, ni ligne cachée de l'export)
        var lignes = zone.Locator(".grille-utilisateurs tbody tr:not(.ligne-vide):has(td):visible");
        // Création ouverte à tout administrateur (rien n'est créé ici : le bouton reste éteint sans nom) ; la liste montre sa
        // barre de défilement
        Assert.Equal(1, await zone.Locator("form.nouvel-utilisateur").CountAsync());
        Assert.True(await zone.Locator("form.nouvel-utilisateur button[type=submit]").IsDisabledAsync());
        Assert.Equal(1, await zone.Locator(".zone-utilisateurs.zone-defilement").CountAsync());
        if (await lignes.CountAsync() == 0) return;   // tables DRT* vides sur cette base : rien de plus à lire

        // Fiche du premier : une société choisie, des droits résultants, chacun avec son origine
        await ecran.AgirAsync(() => lignes.First.ClickAsync());
        var fiche = zone.Locator(".fiche-utilisateur");
        await fiche.WaitForAsync();
        // Identité : en saisie (champs alignés) ou en lecture avec la raison, selon les sociétés de l'utilisateur
        Assert.Equal(1, await fiche.Locator(".identite-saisie, .identite-fermee").CountAsync());
        if (await fiche.Locator(".choix-societe button").CountAsync() > 0)
        {
            Assert.Equal(1, await fiche.Locator(".choix-societe button.actif").CountAsync());
            var droits = fiche.Locator(".grille-droits tbody tr");
            Assert.True(await droits.CountAsync() > 0, "Aucun droit résultant affiché.");
            Assert.Equal(await droits.CountAsync(), await fiche.Locator(".grille-droits td.origine:not(:empty)").CountAsync());
        }
        Assert.Empty(ecran.Incidents);
    }

    // Réglage d'une société : le parcours retouche le brouillon (portée, exception), lit l'aperçu, puis ANNULE. Il n'enregistre
    // jamais : le premier enregistrement fermerait la reprise de l'ancien système sur la base d'essai.
    [FactParcoursDemo]
    public async Task Retoucher_le_reglage_d_une_societe_puis_annuler()
    {
        await using var ecran = await navigateur.OuvrirAsync();
        await ecran.AllerAsync("/administration/utilisateurs");
        var page = ecran.Page;
        var zone = page.Locator(".page-admin-droits");
        await zone.Locator("p.erreur[role=alert], form.ligne-champs").First.WaitForAsync();
        if (await zone.Locator("p.erreur", new() { HasText = "Accès refusé" }).CountAsync() > 0) return;

        await ecran.AgirAsync(() => zone.Locator("form button[type=submit]").ClickAsync());
        var lignes = zone.Locator(".grille-utilisateurs tbody tr:not(.ligne-vide):has(td):visible");
        if (await lignes.CountAsync() == 0) return;
        await ecran.AgirAsync(() => lignes.First.ClickAsync());
        var reglage = zone.Locator(".reglage-societe");
        if (await reglage.CountAsync() == 0) return;   // utilisateur sans société
        var enregistrer = reglage.Locator(".actions-reglage button.bouton-principal");
        var annuler = reglage.Locator(".actions-reglage button.bouton-annuler");

        // Rien de modifié : rien à enregistrer
        await Assertions.Expect(enregistrer).ToBeDisabledAsync();
        Assert.Equal(0, await reglage.Locator(".non-enregistre").CountAsync());

        // Portée changée : ●, aperçu annoncé, enregistrement possible
        var portee = reglage.Locator("select.choix-portee");
        var avant = await portee.InputValueAsync();
        await ecran.AgirAsync(() => portee.SelectOptionAsync(avant == "1" ? "2" : "1"));
        await Assertions.Expect(reglage.Locator(".non-enregistre")).ToHaveCountAsync(1);
        await Assertions.Expect(zone.Locator(".badge-modifie")).ToHaveCountAsync(1);
        await Assertions.Expect(enregistrer).ToBeEnabledAsync();

        // Une exception en moins sur le premier droit permis : l'aperçu le montre refusé, « retiré par exception »
        var permis = zone.Locator(".grille-droits tbody tr", new() { Has = page.Locator(".badge-commande") });
        if (await permis.CountAsync() > 0 && await reglage.Locator(".exceptions li").CountAsync() == 0)
        {
            var libelle = (await permis.First.Locator("td").Nth(1).InnerTextAsync()).Trim();
            var ajout = reglage.Locator(".ajout-reglage").Last;
            await ajout.Locator("select").First.SelectOptionAsync(new SelectOptionValue { Label = libelle });
            await ajout.Locator("select").Nth(1).SelectOptionAsync("-");
            await ecran.AgirAsync(() => ajout.Locator("button").ClickAsync());
            await Assertions.Expect(reglage.Locator(".exceptions li.modifie")).ToHaveCountAsync(1);
            var ligne = zone.Locator(".grille-droits tbody tr", new() { Has = page.Locator($"td:text-is(\"{libelle.Replace("\"", "\\\"")}\")") }).First;
            await Assertions.Expect(ligne.Locator(".badge-echec")).ToHaveCountAsync(1);
            await Assertions.Expect(ligne.Locator("td.origine")).ToContainTextAsync("retiré par exception");
        }

        // Ouvrir un utilisateur avec un brouillon non enregistré : confirmation dans l'écran, « Continuer la saisie » garde tout
        await lignes.First.ClickAsync();
        var confirmation = zone.Locator(".bandeau-admin .confirmation");   // dans le bandeau collant
        await Assertions.Expect(confirmation).ToHaveCountAsync(1);
        await Assertions.Expect(confirmation).ToBeInViewportAsync();   // en vue, même la fiche ouverte plus bas
        await confirmation.Locator("button.bouton-principal").ClickAsync();
        await Assertions.Expect(confirmation).ToHaveCountAsync(0);
        await Assertions.Expect(reglage.Locator(".non-enregistre")).ToHaveCountAsync(1);

        // Le code sur la société se retouche aussi (il compte dans le brouillon)
        var code = reglage.Locator("input.code");
        var codeAvant = await code.InputValueAsync();
        await code.FillAsync("ESSAI");
        await ecran.AgirAsync(() => code.BlurAsync());
        await Assertions.Expect(reglage.Locator("label.modifie input.code")).ToHaveCountAsync(1);

        // Retirer de la société avec un brouillon : d'abord la confirmation du brouillon, jamais le retrait direct
        await reglage.Locator("button.bouton-retrait").ClickAsync();
        await Assertions.Expect(confirmation).ToHaveCountAsync(1);
        await Assertions.Expect(confirmation).ToContainTextAsync("ne sont pas enregistrées");
        await confirmation.Locator("button.bouton-principal").ClickAsync();

        // Annuler : le brouillon revient à ce qui est enregistré
        await annuler.ClickAsync();
        await Assertions.Expect(code).ToHaveValueAsync(codeAvant);

        // Sans brouillon, « Retirer de la société… » demande confirmation dans l'écran ; « Annuler » ne retire rien
        await reglage.Locator("button.bouton-retrait").ClickAsync();
        await Assertions.Expect(confirmation).ToContainTextAsync("Retirer");
        await confirmation.Locator("button:not(.bouton-principal)").ClickAsync();
        await Assertions.Expect(confirmation).ToHaveCountAsync(0);
        Assert.Equal(1, await reglage.CountAsync());

        // Copier les droits d'un autre utilisateur de la liste : confirmation dans l'écran, « Annuler » ne copie rien
        var copie = zone.Locator("form.copie-droits");
        if (await copie.Locator("select option").CountAsync() > 1)
        {
            await copie.Locator("select").SelectOptionAsync(new SelectOptionValue { Index = 1 });
            await copie.Locator("button[type=submit]").ClickAsync();
            await Assertions.Expect(confirmation).ToContainTextAsync("Copier sur");
            await Assertions.Expect(confirmation).ToContainTextAsync("remplacent");
            await confirmation.Locator("button:not(.bouton-principal)").ClickAsync();
            await Assertions.Expect(confirmation).ToHaveCountAsync(0);
        }
        await Assertions.Expect(reglage.Locator(".non-enregistre")).ToHaveCountAsync(0);
        await Assertions.Expect(zone.Locator(".badge-modifie")).ToHaveCountAsync(0);
        Assert.Equal(avant, await portee.InputValueAsync());
        await Assertions.Expect(enregistrer).ToBeDisabledAsync();
        Assert.Empty(ecran.Incidents);
    }
}

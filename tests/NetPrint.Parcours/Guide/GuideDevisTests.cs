using Microsoft.Playwright;

namespace NetPrint.Parcours.Guide;

// Essai du guide utilisateur produit par les parcours (02/12) sur les devis : la fiche « Trouver un devis et imprimer son
// récapitulatif » (pas à pas illustré) et la fiche de référence de la liste des devis. Lecture seule : ni saisie, ni
// nouveau devis (verrou, compteur). Client d'essai seulement (les captures vont dans le dépôt et la documentation) :
// NETPRINT_PARCOURS_GUIDE_CLIENT, « compte général/compte client » (défaut 411029/1, client d'essai de la société 29).
[Collection(CollectionNavigateur.Nom)]
public sealed class GuideDevisTests(Navigateur navigateur)
{
    private static string Client => Environment.GetEnvironmentVariable("NETPRINT_PARCOURS_GUIDE_CLIENT") is { Length: > 0 } c ? c : "411029/1";

    [FactGuide]
    public async Task Trouver_un_devis_et_imprimer_son_recapitulatif()
    {
        await using var ecran = await navigateur.OuvrirAsync();
        var page = ecran.Page;
        var fiche = new FicheGuide("devis-trouver-imprimer", "Trouver un devis et imprimer son récapitulatif",
            "Retrouver les devis d'un client, ouvrir le détail de l'un d'eux et imprimer son récapitulatif en PDF.");

        await ecran.AllerAsync("/ventes/devis");
        var criteres = page.Locator("form.panneau-criteres");
        var corps = page.Locator(".ecran-corps");
        // L'écran garde la dernière recherche de la session (liste non anonymisée) : critères effacés, capture des seuls critères
        await ecran.AgirAsync(() => criteres.Locator("button.bouton-gomme").ClickAsync());
        await fiche.EtapeAsync("Ouvrir l'écran des devis\nÀ l'accueil, domaine **Ventes**, entrée **Devis**. L'écran s'ouvre sur les "
            + "critères de recherche : rien n'est chargé tant qu'on n'a pas lancé de recherche.", criteres);

        var (general, auxiliaire) = (Client.Split('/')[0], Client.Split('/')[1]);
        var champClient = criteres.Locator(".champ", new() { HasText = "Client" }).First;
        await champClient.Locator("input[title='Compte général']").FillAsync(general);
        await champClient.Locator("input[title^='Compte client']").FillAsync(auxiliaire);
        await fiche.EtapeAsync($"Saisir le client\nDans **{await Libelle(champClient)}**, le compte général puis le compte client "
            + $"(ici {general} / {auxiliaire}). Le bouton **…** cherche le client par son nom. On peut aussi chercher par n° de devis, "
            + "désignation, dates, représentant…", criteres, champClient);

        var rechercher = criteres.Locator("button[type=submit]");
        await fiche.EtapeAsync($"Lancer la recherche\nCliquer sur **{Net(await rechercher.InnerTextAsync())}** (ou appuyer sur Entrée).",
            criteres, rechercher);
        await ecran.AgirAsync(() => rechercher.ClickAsync());

        var lignes = page.Locator("table.grille tbody tr:not(.ligne-vide):has(td):visible");
        if (await lignes.CountAsync() == 0) Assert.Fail($"Aucun devis pour le client {Client} dans la société {Environnement.Societe}.");
        // NP11F est une copie de données réelles : nom du client et désignations remplacés sur les captures
        foreach (var nom in await Cellules(page, "Nom")) fiche.Anonymes.TryAdd(nom, "CLIENT EXEMPLE");
        foreach (var (designation, i) in (await Cellules(page, "Désignation")).Select((d, i) => (d, i + 1)))
            fiche.Anonymes.TryAdd(designation, $"Travail d'exemple {i}");
        await ecran.AgirAsync(() => lignes.First.Locator("td").First.ClickAsync());
        // Le clic a pu faire défiler la grille sur le côté : la capture la montre depuis sa première colonne
        await page.Locator(".zone-grille").EvaluateAsync("z => z.scrollLeft = 0");
        var detail = page.Locator(".barre-outils button", new() { HasText = "Détail du devis" });
        await fiche.EtapeAsync("Choisir le devis\nLes devis s'affichent, les plus récents d'abord. Un clic sélectionne le devis (ligne en "
            + $"bleu), puis **{Net(await detail.InnerTextAsync())}**, ou directement un double-clic sur la ligne. Le clic droit sur la "
            + "ligne propose les mêmes actions.", corps, detail);

        // Relevé de la liste pour la fiche de référence, pendant qu'elle est affichée (menu du clic droit compris)
        var capture = Path.Combine(Depot.Images, "reference-devis-liste.png");
        await FicheGuide.CaptureAsync(corps, null, capture, fiche.Anonymes);
        await ecran.AgirAsync(() => lignes.First.ClickAsync(new() { Button = MouseButton.Right }));
        var menu = (await page.Locator("ul.menu-contextuel:visible li:not(.separateur)").AllInnerTextsAsync()).Select(Net).Where(m => m != "").ToArray();
        await ecran.AgirAsync(() => page.Keyboard.PressAsync("Escape"));
        if (await page.Locator("ul.menu-contextuel:visible").CountAsync() > 0)
            await ecran.AgirAsync(() => page.Mouse.ClickAsync(1300, 120));
        var plus = criteres.Locator("button.bouton-lien", new() { HasTextString = "critères" });
        await ecran.AgirAsync(() => plus.ClickAsync());   // « ▾ Plus de critères » : critères secondaires relevés aussi
        var releve = await ReferenceEcran.ReleverAsync(page);
        await ecran.AgirAsync(() => plus.ClickAsync());
        ReferenceEcran.Ecrire("devis-liste", "Liste des devis",
            "Écran d'entrée **Devis** du domaine Ventes : chercher les devis, puis ouvrir leur détail, leur saisie ou leurs "
            + "compléments (documents, échec, tags, tableaux du calcul, récapitulatif PDF).",
            releve, menu, "../images/reference-devis-liste.png", AMain);

        await ecran.AgirAsync(() => lignes.First.DblClickAsync());
        await page.Locator("nav.onglets-detail").WaitForAsync();
        await fiche.EtapeAsync("Lire le détail\nLe détail du devis s'ouvre. **Par atelier** / **Par élément** change la présentation ; "
            + "les onglets donnent les ateliers (sections, opérations, sous-totaux), le papier, les matières, la sous-traitance, "
            + "le transport et les frais annexes.", corps, page.Locator("nav.onglets-detail"));

        var recap = page.Locator(".barre-outils a", new() { HasText = "Récapitulatif" });
        await fiche.EtapeAsync($"Imprimer le récapitulatif\n**{Net(await recap.InnerTextAsync())}** ouvre le récapitulatif PDF du devis "
            + "dans un nouvel onglet du navigateur, d'où on l'imprime ou l'enregistre.", page.Locator(".barre-outils"), recap);

        fiche.Ecrire("- **← Liste des devis** ramène à la liste, avec les mêmes critères et le même devis sélectionné.\n"
            + "- Un représentant limité ne voit que ses propres devis, quels que soient les critères.\n"
            + "- Le récapitulatif peut aussi s'imprimer depuis la liste, sans ouvrir le détail (bouton de la barre ou clic droit).");

        var defauts = (await ecran.DefautsAsync()).Where(d => !d.Contains("chargée(s) à l'ouverture")).ToList();   // une fiche se lit à l'ouverture
        await ecran.AllerAsync("/ventes/devis");
        Assert.Empty(defauts);
    }

    // Ce que l'écran ne montre pas (règles des services), écrit à la main : à tenir à jour avec ConsultationDevisService
    private const string AMain = """
        ## Règles de la recherche

        !!! note "Section écrite à la main"
            Le reste de la fiche est relevé dans l'écran ; ces règles viennent du service de consultation des devis.

        - La recherche ne se lance que sur demande (bouton **🔍 Rechercher** ou Entrée) : rien n'est chargé à l'ouverture.
        - Un représentant limité (fiche du représentant) ne voit que ses devis : un autre représentant saisi est refusé.
        - **▾ Plus de critères** affiche les critères secondaires ; une étoile (`*`) signale des critères cachés déjà remplis.
        - La liste se trie et se filtre par les en-têtes de colonnes ; clic droit sur la grille : **Exporter vers Excel**.
        """;

    // Textes distincts et non vides d'une colonne de la grille, repérée par son en-tête
    private static async Task<string[]> Cellules(IPage page, string colonne) =>
        await page.EvaluateAsync<string[]>("""
            colonne => {
                const net = t => (t || '').replace(/\s+/g, ' ').trim();
                const entetes = [...document.querySelectorAll('table.grille-principale thead th')];
                const i = entetes.findIndex(th => net(th.querySelector('.entete-contenu')?.textContent).replace(/[⏷▲▼↑↓]/g, '').trim() === colonne);
                if (i < 0) return [];
                const textes = [...document.querySelectorAll('table.grille-principale tbody tr')]
                    .map(l => net(l.children[i]?.textContent)).filter(t => t.length > 2);
                return [...new Set(textes)];
            }
            """, colonne);

    private static async Task<string> Libelle(ILocator champ) =>
        Net(await champ.Locator(":scope > span").First.EvaluateAsync<string>(
            "e => [...e.childNodes].filter(n => n.nodeType === 3 || n.nodeType === 1 && !n.matches('.explication')).map(n => n.textContent).join(' ')"));

    private static string Net(string texte) => string.Join(' ', texte.Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries));
}

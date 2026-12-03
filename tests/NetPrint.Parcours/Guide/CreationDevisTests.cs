using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace NetPrint.Parcours.Guide;

// Fiches « Créer un devis » du guide utilisateur (02/12) : un devis d'étuis (société 8), d'étiquettes (22) et de coffret
// (29), saisis à partir d'un devis vierge en suivant le guide création, puis enregistrés et imprimés (récapitulatif PDF
// joint à la fiche). L'enregistrement crée un vrai devis dans NP11F : seulement avec NETPRINT_PARCOURS_GUIDE_CREATION=1
// (sinon la fiche s'arrête avant). Journal des points restants du guide création à chaque étape : %TEMP%\np-creation-*.txt
[Collection(CollectionNavigateur.Nom)]
public sealed partial class CreationDevisTests(Navigateur navigateur)
{
    private static bool Enregistrer => Environment.GetEnvironmentVariable("NETPRINT_PARCOURS_GUIDE_CREATION") == "1";

    // Attente d'une modification de la page après une saisie (Ecran.AttenteChangement) : NETPRINT_PARCOURS_GUIDE_ATTENTE (ms)
    private static int Attente => int.TryParse(Environment.GetEnvironmentVariable("NETPRINT_PARCOURS_GUIDE_ATTENTE"), out var ms) ? ms : 1_500;

    // Les trois variantes (une société chacune) ; NETPRINT_PARCOURS_GUIDE_VARIANTES=etui,coffret
    // pour n'en jouer qu'une partie
    [FactGuide]
    public async Task Creer_les_devis()
    {
        var choix = (Environment.GetEnvironmentVariable("NETPRINT_PARCOURS_GUIDE_VARIANTES") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var scenarios = ScenariosDevis.Tous.Where(s => choix.Length == 0 || choix.Any(c => s.Nom.EndsWith(c, StringComparison.OrdinalIgnoreCase))).ToList();
        Assert.NotEmpty(scenarios);
        // L'une après l'autre (David, 02/12) : en parallèle, trois navigateurs et trois calculs de devis manquent de mémoire
        // sur le poste ; une variante en échec n'empêche pas les suivantes
        var echecs = new List<string>();
        foreach (var sc in scenarios)
        {
            try { await Creer_un_devis(sc); }
            catch (Exception ex) { echecs.Add($"{sc.Nom} : {ex.Message}"); }
        }
        Assert.Empty(echecs);
    }

    private async Task Creer_un_devis(ScenarioDevis sc)
    {
        var chrono = System.Diagnostics.Stopwatch.StartNew();
        var journal = new List<string>();
        await using var ecran = await navigateur.OuvrirAsync(sc.Societe);
        ecran.AttenteChangement = Attente;
        var page = ecran.Page;
        var corps = page.Locator(".ecran-corps");
        var fiche = new FicheGuide(sc.Nom, sc.Titre,
            sc.Introduction + $"\n\nValeurs reprises d'un devis réel ({sc.Reference}). À chaque étape, le **guide création** "
            + "(bouton **?** de la saisie) indique ce qu'il reste à faire.")
        {
            // Sans enregistrement, la fiche s'arrête avant « Enregistrer » : brouillon hors du dépôt, les fiches publiées restent
            Racine = Enregistrer ? Depot.Guide : Path.Combine(Path.GetTempPath(), "np-guide-brouillon"),
        };
        try
        {
            // ---------- 1. Nouveau devis ----------
            await ecran.AllerAsync("/ventes/devis");
            var nouveau = page.Locator(".barre-outils button", new() { HasText = "Nouveau devis" });
            await fiche.EtapeAsync($"Nouveau devis\nÉcran **Devis** (domaine Ventes), bouton **{Net(await nouveau.InnerTextAsync())}**.",
                page.Locator(".barre-outils"), nouveau);
            await ecran.AgirAsync(() => nouveau.ClickAsync());

            var fenetre = page.Locator("form.nouveau-devis");
            await Saisir(ecran, fenetre.Locator("input[data-colonne='D5000F.RGEN']"), sc.General);
            await Saisir(ecran, fenetre.Locator("input[data-colonne='D5000F.RCLI']"), sc.Client);
            await Saisir(ecran, fenetre.Locator("input[data-colonne='D5000F.DECAT']"), sc.Categorie);
            await Saisir(ecran, fenetre.Locator("input[data-colonne='D5000F.DESCAT']"), sc.SousCategorie);
            await fiche.EtapeAsync("Client et produit\nOrigine **Devis vierge**, type **Devis client ou prospect**. Saisir le client "
                + $"({sc.General} / {sc.Client}), la **catégorie** ({sc.Categorie}) et la **sous-catégorie** ({sc.SousCategorie}) : "
                + "elles déterminent le type de produit, donc les zones proposées, les machines et les rubriques. Le bouton **…** "
                + "de chaque zone ouvre sa liste. Puis **Continuer** : rien n'est encore créé, le n° est attribué à l'enregistrement.",
                fenetre, fenetre.Locator("button[type=submit]"));
            await ecran.AgirAsync(() => fenetre.Locator("button[type=submit]").ClickAsync());
            if (await fenetre.CountAsync() > 0)
            {
                var erreur = fenetre.Locator(".erreur");
                Assert.Fail("Nouveau devis refusé : " + (await erreur.CountAsync() > 0 ? await erreur.InnerTextAsync() : "fenêtre restée ouverte"));
            }
            await page.Locator("nav.onglets").WaitForAsync();

            // ---------- 2. Guide création ----------
            var boutonGuide = page.Locator("button.bouton-guide");
            await ecran.AgirAsync(() => boutonGuide.ClickAsync());
            var guide = page.Locator("aside.fenetre-guide");
            await Noter(journal, guide, "ouverture");
            await fiche.EtapeAsync("Le guide création\nLa saisie s'ouvre sur l'en-tête. Le bouton **?** (en haut à droite) ouvre le "
                + "**guide création** : l'étape en cours et ce qui manque (✕ à renseigner, ! à vérifier). Un clic sur une ligne "
                + "ouvre l'onglet et montre la zone ; la case **Vu** confirme une valeur proposée. Il ne bloque rien : on peut "
                + "saisir dans l'ordre que l'on veut.", corps, guide);

            // ---------- 3. En-tête ----------
            await Onglet(ecran, "En-tête");
            await Saisir(ecran, page.Locator("input[data-colonne='D5000F.DEDES1']"), sc.Designation);
            await Saisir(ecran, page.Locator(".bandeau-prix input[data-colonne='D5000F.DEQTED']"), sc.Quantite.ToString());
            await Saisir(ecran, page.Locator("input[data-colonne='D5000F.DELRFF']"), Texte(sc.Largeur));
            await Saisir(ecran, page.Locator("input[data-colonne='D5000F.DEHAFF']"), Texte(sc.Hauteur));
            if (sc.Cote3 > 0 && await page.Locator("input[data-colonne='D5000F.DE3CFF']").CountAsync() > 0)
                await Saisir(ecran, page.Locator("input[data-colonne='D5000F.DE3CFF']"), Texte(sc.Cote3));
            if (await page.Locator("input[data-colonne='D5000F.DETXGA']").CountAsync() > 0)
                await Saisir(ecran, page.Locator("input[data-colonne='D5000F.DETXGA']"), sc.Gache.ToString());
            // Nombre d'éléments (selon le type de produit) et fabricant, si celui du profil n'existe pas dans la société
            if (await page.Locator("input[data-colonne='D5000F.DENCAH']").CountAsync() > 0)
                await Saisir(ecran, page.Locator("input[data-colonne='D5000F.DENCAH']"), sc.Elements.Length.ToString());
            var erreursEntete = page.Locator("ul.erreurs-livraison");
            if (await erreursEntete.CountAsync() > 0 && (await erreursEntete.First.InnerTextAsync()).Contains("Fabricant"))
            {
                var fabricant = page.Locator("label.champ-saisie", new() { Has = page.Locator("span:text-is('Fabricant')") }).Locator("select");
                var valeur = await fabricant.EvaluateAsync<string>(
                    "s => ([...s.options].find(o => o.value.trim() && !o.text.includes('inconnu')) || {}).value || ''");
                journal.Add("Fabricant choisi : " + valeur);
                if (valeur != "") await ecran.AgirAsync(() => fabricant.SelectOptionAsync(valeur));
            }
            await CocherVus(ecran, guide);
            await Noter(journal, guide, "en-tête");
            await FermerGuide(ecran, guide);
            await FermerGuide(ecran, guide);
            await fiche.EtapeAsync("L'en-tête\nOnglet **En-tête** : la **désignation** du devis, le **format fini** (largeur × hauteur"
                + (sc.Cote3 > 0 ? " × 3e côté" : "") + ") et le **% de gâche au tirage**. La **quantité** se saisit dans le bandeau "
                + "des prix, en haut : chaque modification relance le calcul. Selon le type de produit, d'autres zones sont "
                + "demandées (nombre d'éléments, fabricant…) : le guide les signale. Le représentant, l'interlocuteur et la norme "
                + "sont repris du client.", corps, page.Locator("input[data-colonne='D5000F.DEDES1']"));

            // ---------- 4. Éléments ----------
            for (var i = 0; i < sc.Elements.Length; i++)
            {
                var el = sc.Elements[i];
                await Onglet(ecran, "Éléments");
                if (i > 0)
                    await ecran.AgirAsync(() => page.Locator(".barre-fabrication button", new() { HasText = "Ajouter un élément" }).ClickAsync());
                await ChoisirElement(ecran, i);
                await Saisir(ecran, page.Locator("input[data-colonne='D60001.DDDESI']"), el.Designation);
                await ChoisirMachine(ecran, el.Machine, journal);
                if (el.Recto > 0 || el.Verso > 0)
                {
                    await Saisir(ecran, page.Locator("input[data-colonne='D60001.DDCRO']"), el.Recto.ToString());
                    await Saisir(ecran, page.Locator("input[data-colonne='D60001.DDCVO']"), el.Verso.ToString());
                }
                if (el.Identiques > 0 && await page.Locator("input[data-colonne='D60001.DDIDEM']").CountAsync() > 0)
                    await Saisir(ecran, page.Locator("input[data-colonne='D60001.DDIDEM']"), el.Identiques.ToString());
                await Saisir(ecran, page.Locator("input[data-colonne='D60001.DDPOSE']"), el.Poses.ToString());
                await Saisir(ecran, page.Locator("input[data-colonne='D60001.DDPAPI']"), el.Papier.ToString());
                if (el.TirageLargeur > 0)
                {
                    await Saisir(ecran, page.Locator("input[data-colonne='D60001.DDLRFT']"), el.TirageLargeur.ToString());
                    await Saisir(ecran, page.Locator("input[data-colonne='D60001.DDHAFT']"), el.TirageHauteur.ToString());
                }
                if (el.GacheFixe > 0)
                    await Saisir(ecran, page.Locator("input[data-colonne='D60001.DDNTRG']"), el.GacheFixe.ToString());
                await CocherVus(ecran, guide);
                await Noter(journal, guide, $"élément {i + 1}");
                await FermerGuide(ecran, guide);
                if (i == 0)
                    await fiche.EtapeAsync($"Le premier élément\nOnglet **Éléments** : un élément = une partie du produit imprimée ou "
                        + $"coupée à part (ici « {el.Designation} »). Saisir sa **désignation**, la **machine** ("
                        + $"{el.Machine}), les **couleurs** recto / verso, les **poses** ({el.Poses} par feuille), le **code papier** "
                        + $"({el.Papier} : sorte, grammage, format et prix sont repris de la fiche papier), le **format de tirage** "
                        + "et la **gâche fixe**. Le cadre **Calcul** montre aussitôt les tours, le poids et la valeur du papier.",
                        corps, page.Locator(".grille-saisie"));
                else if (i == sc.Elements.Length - 1)
                    await fiche.EtapeAsync($"Les autres éléments\n**＋ Ajouter un élément** ajoute un élément vierge (valeurs par défaut "
                        + "du type de produit) ; **⧉ Copier l'élément** en fait une copie complète, à retoucher. Ici : "
                        + string.Join(", ", sc.Elements.Skip(1).Select(x => $"« {x.Designation} »")) + ". Le sélecteur au-dessus "
                        + "de la barre passe d'un élément à l'autre.", corps, page.Locator(".selecteur-elements"));
            }

            // Nombre d'éléments de l'en-tête sans zone pour ce type de produit (1680) : contrôle forcé, comme le propose le guide
            await Onglet(ecran, "En-tête");
            var erreurs1680 = page.Locator("ul.erreurs-livraison li", new() { HasTextString = "(1680)" });
            if (await erreurs1680.CountAsync() > 0)
            {
                var forcer = page.Locator("label.interrupteur", new() { HasTextString = "Forcer le contrôle du nombre" }).Locator("input");
                if (!await forcer.IsCheckedAsync()) await ecran.AgirAsync(() => forcer.ClickAsync());
                journal.Add("Contrôle du nombre d'éléments forcé");
            }

            // ---------- 5. Fabrication : rubriques de chaque élément ----------
            for (var i = 0; i < sc.Elements.Length; i++)
            {
                await Onglet(ecran, "Fabrication");
                await ChoisirElementFabrication(ecran, sc.Elements[i].Designation);
                var captureRubriques = i == 0;
                await Rubriques(ecran, sc.Elements[i].Rubriques, journal, captureRubriques ? fiche : null,
                    $"Les rubriques de « {sc.Elements[i].Designation} »");
                await Noter(journal, guide, $"rubriques élément {i + 1}");
                if (i == 0)
                    await fiche.EtapeAsync("Les lignes de fabrication\nAprès validation, l'onglet **Fabrication** montre les lignes "
                        + "calculées de l'élément (opérations, matières), avec leur valeur. **Modifier les lignes** affiche les "
                        + "réponses et permet de forcer une ligne ; **＋ Ajouter une ligne…** ajoute une opération, une matière ou une "
                        + "sous-traitance à la main. Même chose pour chaque élément.", corps, page.Locator("table.tableau-fabrication"));
            }

            // ---------- 6. Façonnage ----------
            await Onglet(ecran, "Fabrication");
            await ChoisirElementFabrication(ecran, "Façonnage");
            if (await page.Locator("input[data-colonne='D5000F.DEEMBP']").CountAsync() > 0)
                await Saisir(ecran, page.Locator("input[data-colonne='D5000F.DEEMBP']"), sc.EmballagePar.ToString());
            if (sc.RubriquesFaconnage.Length > 0)
                await Rubriques(ecran, sc.RubriquesFaconnage, journal, null, "");
            await Noter(journal, guide, "façonnage");
            await fiche.EtapeAsync($"Le façonnage\nToujours dans **Fabrication**, l'élément **Façonnage** porte ce qui concerne le "
                + $"produit fini : **Emballage par** ({sc.EmballagePar} exemplaires par carton) et ses rubriques (ici "
                + string.Join(", ", sc.RubriquesFaconnage) + "), choisies comme pour un élément.", corps,
                page.Locator("input[data-colonne='D5000F.DEEMBP']"));

            // ---------- 7. Livraison ----------
            await Onglet(ecran, "Livraison");
            await Noter(journal, guide, "livraison");
            await fiche.EtapeAsync("La livraison\nOnglet **Livraison** : enlèvement ou livraison, nombre de lieux, transporteur. Les "
                + "valeurs du client sont proposées ; le guide signale ce qui manque.", corps);

            // ---------- 8. Récap ----------
            await Onglet(ecran, "Récap");
            await Noter(journal, guide, "récap");
            await fiche.EtapeAsync("Le récapitulatif et le prix\nOnglet **Récap** : le pied du devis (prix de revient, PV mini, PV "
                + "conseillé) et l'**unité de vente**. Le **PV remis** (prix proposé au client) peut être saisi maintenant ou plus "
                + "tard, depuis la saisie du devis.", corps);

            // ---------- 9. Enregistrement ----------
            await CocherVus(ecran, guide);
            await Noter(journal, guide, "avant enregistrement");
            var enregistrer = page.Locator(".barre-outils .bouton-principal");
            journal.Add("Bouton d'enregistrement : " + await enregistrer.GetAttributeAsync("title") + " ; activé " + await enregistrer.IsEnabledAsync());
            if (!Enregistrer)
            {
                await fiche.EtapeAsync($"Enregistrer\n**{Net(await enregistrer.InnerTextAsync())}** crée le devis et lui donne son n°.",
                    page.Locator(".barre-outils"), enregistrer);
                fiche.Ecrire(AsSavoir(sc));
                return;
            }
            Assert.True(await enregistrer.IsEnabledAsync(), "Enregistrement impossible : " + await enregistrer.GetAttributeAsync("title"));
            await fiche.EtapeAsync($"Enregistrer\nQuand le guide ne signale plus rien, **{Net(await enregistrer.InnerTextAsync())}** "
                + "crée le devis et lui attribue son n°.", page.Locator(".barre-outils"), enregistrer);
            await ecran.AgirAsync(() => enregistrer.ClickAsync());
            var confirmation = page.Locator(".fenetre.dialogue");
            await confirmation.WaitForAsync();
            journal.Add("Confirmation : " + Net(await confirmation.InnerTextAsync()));
            await fiche.EtapeAsync("Confirmer\nUne confirmation rappelle le **PRA** et le **PV conseillé** (et les anomalies de calcul "
                + "éventuelles) avant de créer le devis : **Valider**.", confirmation, confirmation.Locator(".bouton-principal"));
            await ecran.AgirAsync(() => confirmation.Locator(".bouton-principal").ClickAsync());
            await page.WaitForFunctionAsync("() => !location.pathname.includes('/nouveau')", null, new() { Timeout = 60_000 });
            await ecran.AttendreAsync();
            journal.Add("Après enregistrement : " + page.Url);

            // ---------- 10. Le devis créé et son récapitulatif PDF ----------
            await page.Locator(".barre-outils a", new() { HasText = "Récapitulatif" }).WaitForAsync();
            var numero = NumeroDevis().Match(await corps.InnerTextAsync()) is { Success: true } m ? m.Groups[1].Value : "?";
            journal.Add("Devis créé : " + numero);
            var recap = page.Locator(".barre-outils a", new() { HasText = "Récapitulatif" });
            await fiche.EtapeAsync($"Le devis créé\nLe devis est créé (ici **{numero}**) et sa fiche s'ouvre : détail par atelier ou "
                + $"par élément, tableau des prix, offre. **{Net(await recap.InnerTextAsync())}** ouvre son récapitulatif PDF.",
                corps, recap);
            // Lien relatif à la base du document ; adresse claire acceptée venant de NetPrint (comme un nouvel onglet) : redirigée
            // vers son jeton
            var adresse = await page.EvaluateAsync<string>("h => new URL(h, document.baseURI).href", await recap.GetAttributeAsync("href"));
            var reponse = await page.Context.APIRequest.GetAsync(adresse,
                new() { Headers = new Dictionary<string, string> { ["Sec-Fetch-Site"] = "same-origin" } });
            Assert.True(reponse.Ok, $"Récapitulatif PDF : HTTP {reponse.Status}");
            var pdf = $"{sc.Nom}-recapitulatif.pdf";
            await File.WriteAllBytesAsync(Path.Combine(fiche.Images, pdf), await reponse.BodyAsync());
            fiche.Ajouter($"Le récapitulatif du devis {numero} : [{pdf}](../images/{pdf}).\n\n<!-- pdf: ../images/{pdf} -->");
            fiche.Ecrire(AsSavoir(sc));
            await ecran.AllerAsync("/ventes/devis");   // quitte la fiche
        }
        finally
        {
            journal.Add($"Durée : {chrono.Elapsed.TotalSeconds:0} s ; {ecran.Gestes} gestes, {ecran.DureeGestes.TotalSeconds:0} s ; "
                + $"{ecran.GestesSansChangement} sans modification de la page (attente {ecran.AttenteChangement} ms)");
            File.WriteAllLines(Path.Combine(Path.GetTempPath(), $"np-creation-{sc.Nom}.txt"), journal);
        }
    }

    private static string AsSavoir(ScenarioDevis sc) =>
        "- **Copier un devis existant** est souvent plus rapide : liste des devis, **✏️ Saisie…** puis **Copier** (ou "
        + "**Renouveler**). Le devis copié garde ses éléments et ses rubriques ; on retouche la quantité, les formats, le papier.\n"
        + "- **Annuler les modifications** revient aux valeurs d'origine ; **← Devis** quitte sans rien créer.\n"
        + "- Les valeurs modifiées sont marquées ● ; la valeur d'origine est dans la bulle de la zone.";

    // ---------- Gestes ----------

    private static async Task Saisir(Ecran ecran, ILocator zone, string valeur)
    {
        await zone.First.FillAsync(valeur);
        await ecran.AgirAsync(() => zone.First.DispatchEventAsync("change"));
    }

    private static Task Onglet(Ecran ecran, string libelle) =>
        ecran.AgirAsync(() => ecran.Page.Locator("nav.onglets button", new() { HasTextString = libelle }).First.ClickAsync());

    private static async Task ChoisirElement(Ecran ecran, int rang)
    {
        var boutons = ecran.Page.Locator(".selecteur-elements button");
        await ecran.AgirAsync(() => boutons.Nth(rang).ClickAsync());
    }

    private static async Task ChoisirElementFabrication(Ecran ecran, string designation)
    {
        var bouton = ecran.Page.Locator(".selecteur-elements button", new() { HasTextString = designation });
        if (await bouton.CountAsync() == 0)
            throw new InvalidOperationException($"Élément « {designation} » absent du sélecteur : "
                + string.Join(" | ", await ecran.Page.Locator(".selecteur-elements button").AllInnerTextsAsync()));
        await ecran.AgirAsync(() => bouton.First.ClickAsync());
    }

    private static async Task ChoisirMachine(Ecran ecran, string machine, List<string> journal)
    {
        var choix = ecran.Page.Locator("fieldset:has(> legend:has-text('Impression')) select").First;
        var valeurs = await choix.Locator("option").EvaluateAllAsync<string[]>("os => os.map(o => o.value)");
        if (!valeurs.Contains(machine))
        {
            journal.Add($"Machine {machine} absente de la liste : {string.Join(", ", valeurs)}");
            return;
        }
        await ecran.AgirAsync(() => choix.SelectOptionAsync(machine));
    }

    // Coche exactement les rubriques voulues (celles qui existent dans le tableau), puis donne les réponses du devis de
    // référence (les autres questions gardent leur réponse par défaut) et valide
    private static async Task Rubriques(Ecran ecran, string spec, List<string> journal, FicheGuide? fiche, string titre)
    {
        var voulues = ScenariosDevis.Lire(spec);
        var page = ecran.Page;
        await ecran.AgirAsync(() => page.Locator(".barre-fabrication button", new() { HasText = "Rubriques" }).First.ClickAsync());
        var fenetre = page.Locator(".fenetre-rubriques");
        var cases = fenetre.Locator(".cases-rubriques label");
        var presentes = new List<int>();
        for (var i = 0; i < await cases.CountAsync(); i++)
        {
            var c = cases.Nth(i);
            var code = int.Parse((await c.Locator(".code").InnerTextAsync()).Trim());
            presentes.Add(code);
            var coche = c.Locator("input[type=checkbox]");
            if (await coche.IsCheckedAsync() != voulues.ContainsKey(code)) await ecran.AgirAsync(() => coche.ClickAsync());
        }
        var absentes = voulues.Keys.Except(presentes).ToList();
        if (absentes.Count > 0) journal.Add("Rubriques absentes du tableau : " + string.Join(", ", absentes) + " (présentes : " + string.Join(", ", presentes) + ")");
        if (fiche is not null)
            await fiche.EtapeAsync(titre + "\nOnglet **Fabrication**, bouton **🧩 Rubriques…** : cocher les rubriques de l'élément "
                + "(PAO, encre, impression, découpe…). ★ marque celles proposées par défaut pour ce type de produit. Ici : "
                + string.Join(", ", voulues.Keys.Intersect(presentes)) + ".", fenetre);

        // Vers les réponses : « Suivant → » (questions obligatoires) ou « Réponses → »
        var versReponses = fenetre.Locator(".pied-fenetre button", new() { HasTextRegex = new("^(Suivant|Réponses)") });
        if (await versReponses.CountAsync() > 0)
        {
            await ecran.AgirAsync(() => versReponses.First.ClickAsync());
            foreach (var (code, reponses) in voulues)
            {
                var bloc = fenetre.Locator("fieldset.questionnaire-rubrique", new() { Has = page.Locator($"legend:text-matches('^{code} ')") });
                if (await bloc.CountAsync() == 0) continue;
                for (var q = 0; q < reponses.Length; q++)
                {
                    var question = bloc.Locator($"label[data-question='{q}']");
                    if (await question.CountAsync() == 0) continue;
                    var valeur = reponses[q];
                    var texte = valeur.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                    if (await question.Locator("select").CountAsync() > 0)
                    {
                        var choisie = await question.Locator("select").EvaluateAsync<bool>("""
                            (s, v) => {
                                const o = [...s.options].find(o => parseFloat(o.value) === v);
                                if (!o) return false;
                                s.value = o.value; s.dispatchEvent(new Event('change', { bubbles: true })); return true;
                            }
                            """, (double)valeur);
                        if (!choisie) journal.Add($"Rubrique {code}, question {q + 1} : valeur {texte} absente de la liste");
                        await ecran.AttendreAsync();
                    }
                    else await Saisir(ecran, question.Locator("input:not([type=checkbox])"), texte);
                }
            }
            if (fiche is not null)
                await fiche.EtapeAsync("Les réponses aux questions\nLes rubriques posent leurs questions (nombre de modèles, % "
                    + "d'encrage, poses, longueur de découpe…) ; * marque une réponse obligatoire, une réponse par défaut est "
                    + "proposée. **Valider** crée les lignes de fabrication de l'élément.", fenetre);
        }
        await ecran.AgirAsync(() => fenetre.Locator(".pied-fenetre .bouton-principal").ClickAsync());
        if (await fenetre.CountAsync() > 0)
        {
            journal.Add("Fenêtre des rubriques restée ouverte : " + string.Join(" / ", await fenetre.Locator(".erreur").AllInnerTextsAsync()));
            await ecran.AgirAsync(() => fenetre.Locator(".pied-fenetre button", new() { HasText = "Annuler" }).ClickAsync());
        }
    }

    // Comme l'utilisateur : coche « Vu » sur les points de l'étape en cours du guide, tant qu'il en reste (une étape
    // terminée laisse place à la suivante)
    private static async Task CocherVus(Ecran ecran, ILocator guide)
    {
        if (await guide.CountAsync() == 0) await ecran.AgirAsync(() => ecran.Page.Locator("button.bouton-guide").ClickAsync());
        for (var tour = 0; tour < 40; tour++)
        {
            var aCocher = guide.Locator(".lignes-guide label.vu-guide input[type=checkbox]:not(:checked)");
            if (await aCocher.CountAsync() == 0) break;
            await ecran.AgirAsync(() => aCocher.First.ClickAsync());
        }
    }

    private static async Task FermerGuide(Ecran ecran, ILocator guide)
    {
        if (await guide.CountAsync() > 0) await ecran.AgirAsync(() => guide.Locator("button.fermer-guide").ClickAsync());
    }

    private static async Task Noter(List<string> journal, ILocator guide, string moment)
    {
        if (await guide.CountAsync() == 0)
        {
            await guide.Page.Locator("button.bouton-guide").ClickAsync();
            await guide.WaitForAsync();
            journal.Add($"== {moment} : " + Net(await guide.InnerTextAsync()));
            await guide.Locator("button.fermer-guide").ClickAsync();
            return;
        }
        journal.Add($"== {moment} : " + Net(await guide.InnerTextAsync()));
    }

    private static string Texte(decimal d) => d.ToString(System.Globalization.CultureInfo.InvariantCulture);

    [GeneratedRegex(@"Devis\s+(\d+/\d+/\d+)")]
    private static partial Regex NumeroDevis();

    private static string Net(string texte) => MotsBlancs().Replace(texte, " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MotsBlancs();
}

// Variante Theory de FactGuide
public sealed class TheoryGuideAttribute : TheoryAttribute
{
    public TheoryGuideAttribute()
    {
        if (Environnement.Absent is { } raison) Skip = raison;
        else if (Environment.GetEnvironmentVariable("NETPRINT_PARCOURS_GUIDE") != "1")
            Skip = "Guide utilisateur : lancer avec NETPRINT_PARCOURS_GUIDE=1 (réécrit docs/guide-utilisateur, voir tests/NetPrint.Parcours/LISEZMOI.md).";
    }
}

using AngleSharp.Dom;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Ecrans.Devis;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Machine d'impression (onglet Éléments) et lignes de fabrication (onglet Fabrication) de la page de saisie du devis.
// Session d'essai de EcranSaisieDevisTests, complétée d'un petit référentiel : machine P1 (imprime l'élément), machine P2
// (sans rubrique d'impression : refusée), une ligne d'impression (roulage P1, sur les exemplaires, au nombre et à la cadence) et une rubrique
// « Pelliculage » (une question « Nombre de faces », de 1 à 2, qui donne le nombre de sa ligne). Moteur de calcul réel.
// Le réaffichage d'une liste ou d'une réponse refusée (@key relancé) n'est pas vérifiable ici : bUnit ne simule pas la
// valeur tapée dans le navigateur.
public sealed class EcranSaisieDevisFabricationTests : ContexteEcran
{
    private static readonly CleDevis Cle = new(14119, 0, 1, "C");
    private readonly SaisieDevisSimulee saisie = new();
    private SessionSaisieDevis? session;
    private string machine = "P1";

    public EcranSaisieDevisFabricationTests()
    {
        Services.AddSingleton<ISaisieDevis>(saisie);
        Services.AddScoped<EtatConsultationDevis>();
        Services.AddSingleton<NetPrint.Web.Commun.ISourceGlossaire, GlossaireDevis>();
        Services.AddSingleton<NetPrint.Web.Commun.Glossaire>();
        saisie.Ouvrir = (c, m, _) => session = EcranSaisieDevisTests.Session(c, m, elements: 1, preparer: Preparer);
    }

    // ---------- Jeu d'essai ----------

    private static readonly RegleCalcul AuNombreEtALaCadence = new()
    {
        Id = "RO", Nom = "Roulage", typeBase = TypeBase.Exemplaires, UtilisationNombre = true, UtilisationCadence = true,
    };

    private static OperationMachine Operation(string section, int numero, string nom) => new()
    {
        section = new Section { Id = section, Nom = section, Atelier = "I" }, Operation = numero, Nom = nom,
        TypeFrais = OperationMachine.FraisProportionnel, TauxHoraireMachine = 100, CadenceStandard = 8000,
    };

    private void Preparer(Devis devis, ReferentielDevis r)
    {
        var p1 = new MachineImpression { Id = "P1", Nom = "Offset 4 couleurs" };
        r.MachinesImpression.AddRange([p1, new MachineImpression { Id = "P2", Nom = "Numérique" }]);

        var e = devis.Elements[0];
        e.machineImpression = machine == "P1" ? p1 : new MachineImpression { Id = machine, Nom = "Ancienne" };
        e.LignesImpression.Add(new LigneFabricationOperation(e)
        {
            regle = AuNombreEtALaCadence, operationMachine = Operation("P1", 1, "Roulage"), Nombre = 1, Cadence = 8000, NumeroLigne = 1,
        });

        var etape = new EtapeProcess(e) { Ordre = 1, Etape = "FAC" };
        var rubrique = new Rubrique
        {
            Id = 410, Nom = "Pelliculage",
            Question1 = new QuestionDefinition { Libelle = "Nombre de faces", BorneMini = 1, BorneMaxi = 2, ReponseParDefaut = 1 },
        };
        var pelliculage = new RubriqueChoisie(etape) { rubrique = rubrique, Reponses = [1, 0, 0, 0, 0] };
        pelliculage.LignesFabrication.Add(new LigneFabricationOperation(e)
        {
            regle = AuNombreEtALaCadence, operationMachine = Operation("PEL", 2, "Pelliculeuse"), Nombre = 1, ReponseNombre = 1,
            Cadence = 3000, NumeroLigne = 2,
        });
        // Ligne dont l'opération n'existe plus dans le paramétrage : affichée grisée, non calculée
        pelliculage.LignesFabrication.Add(new LigneFabricationOperation(e) { regle = AuNombreEtALaCadence, NumeroLigne = 3 });
        etape.RubriquesChoisies.Add(pelliculage);
        e.EtapesProcess.Add(etape);
    }

    // ---------- Aides ----------

    private IRenderedComponent<PageSaisieDevis> Page(string onglet, bool saisieLignes = true)
    {
        var page = Render<PageSaisieDevis>(p => p
            .Add(x => x.Numero, Cle.Numero).Add(x => x.Version, Cle.Version).Add(x => x.Hypothese, Cle.Hypothese).Add(x => x.TypeCout, Cle.TypeCout));
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".chargement")));
        Clic(page.FindAll("nav.onglets button").Single(o => o.TextContent.Trim().StartsWith(onglet, StringComparison.Ordinal)));
        // Recette du 13/11 : grille en lecture par défaut ; ces tests saisissent : interrupteur « Modifier les lignes »
        if (onglet == "Récap") page.WaitForAssertion(() => Assert.Contains("CahierDesCharges", saisie.Appels));
        if (onglet == "Fabrication" && saisieLignes) Changer(page.Find(".barre-fabrication label.interrupteur input"), true);
        return page;
    }

    private static IElement ChampMachine(IRenderedComponent<PageSaisieDevis> page) =>
        page.FindAll("label.champ-saisie").Single(l => l.QuerySelector("span")?.TextContent.Trim() == "Machine");

    private static IElement ListeMachines(IRenderedComponent<PageSaisieDevis> page) => ChampMachine(page).QuerySelector("select")!;

    private static IReadOnlyList<IElement> Lignes(IRenderedComponent<PageSaisieDevis> page) =>
        page.FindAll("table.tableau-fabrication tbody tr:not(.ligne-groupe)");

    // Cellules d’une ligne de fabrication : 0 type, 1 référence, 2 désignation, 3 règle, 4 à 8 boîtes N T C Q D, 9 base,
    // 10 résultat, 11 valeur, 12 commentaire
    private static IElement Cellule(IRenderedComponent<PageSaisieDevis> page, int ligne, int colonne) =>
        Lignes(page)[ligne].QuerySelectorAll("td")[colonne];

    private const int N = 4, T = 5, C = 6, Resultat = 10;

    private static void ColonnesAttendues(IRenderedComponent<PageSaisieDevis> page) =>
        Assert.Equal(13, page.FindAll("table.tableau-fabrication thead th").Count);

    private ElementDevis Element => session!.Devis.Elements[0];

    // ---------- Machine d'impression ----------

    [Fact]
    public void Machine_liste_des_machines_de_tirage_et_sans_impression()
    {
        var page = Page("Éléments");

        var options = ListeMachines(page).QuerySelectorAll("option").Select(o => o.TextContent.Trim()).ToList();
        Assert.Equal(["*** · sans impression", "P1 · Offset 4 couleurs", "P2 · Numérique"], options);
        Assert.Equal("P1", ListeMachines(page).GetAttribute("value"));
        Assert.DoesNotContain("modifie", ChampMachine(page).ClassName);
        Assert.Equal("Machine d'impression", ChampMachine(page).GetAttribute("title"));
    }

    // Machine du devis qui n'est plus une machine de tirage : gardée et signalée dans la liste
    [Fact]
    public void Machine_inconnue_affichee_comme_telle()
    {
        machine = "P9";
        var page = Page("Éléments");

        Assert.Contains(ListeMachines(page).QuerySelectorAll("option"), o => o.TextContent.Trim() == "P9 (inconnue)");
        Assert.Equal("P9", ListeMachines(page).GetAttribute("value"));
    }

    // Remarque de Julien du 23/11 : la machine choisie reste affichée même si les couleurs ne la permettent pas encore
    // (message sous la zone, pas de notification) ; l'impression d'origine est gardée et l'enregistrement est refusé
    // tant que l'élément n'est pas complété
    [Fact]
    public void Machine_refusee_message_et_machine_gardee()
    {
        var page = Page("Éléments");

        Changer(ListeMachines(page), "P2");

        Assert.DoesNotContain(Notifications.Liste, n => n.Genre == "erreur");
        Assert.Equal("P2", ListeMachines(page).GetAttribute("value"));
        Assert.Equal("Aucune rubrique d'impression pour la machine P2 en 0 / 0 / 0 couleurs (9010) : machine P2 gardée, à compléter avant l'enregistrement",
            session!.ErreurImpression(Element));
        Assert.Contains("machine P2 gardée", page.Find(".erreur-impression").TextContent);
        Assert.Equal("P1", Element.machineImpression?.Id);                 // impression P1 gardée en attendant
        Assert.Single(Element.LignesImpression);
        Assert.Equal(1, session.NombreModifications);
        Assert.Contains(session.ErreursElements, x => x.Contains("machine P2 gardée"));   // bloque l'enregistrement
    }

    // « *** » : élément sans impression ; les lignes d'impression sont recréées au nouveau calcul (aucune ici)
    [Fact]
    public void Machine_retiree_element_sans_impression()
    {
        var page = Page("Éléments");

        Changer(ListeMachines(page), "***");

        Assert.True(Element.SansImpression);
        Assert.Contains("modifie", ChampMachine(page).ClassName);
        Assert.Equal("Machine d'origine : P1 ; lignes d'impression et rubriques liées recréées, cadence recalculée",
            ChampMachine(page).GetAttribute("title"));
        Assert.Contains("lignes recréées", ChampMachine(page).ParentElement!.QuerySelector("legend .aide")!.TextContent);
        Assert.Empty(Element.LignesImpression);                               // plus de roulage P1
        Assert.Equal(1, session!.NombreModifications);
        Assert.DoesNotContain(Notifications.Liste, n => n.Genre == "erreur");
    }

    // ---------- Lignes de fabrication ----------

    // Recette du 13/11 : détail du prix de revient du récap : un total papier, un total par atelier, matières, sous-traitance,
    // transport ; la somme est le PRA du calcul
    [Fact]
    public void Recap_detail_du_prix_de_revient_par_atelier()
    {
        saisie.Ateliers = new Dictionary<string, string> { ["I"] = "IMPRESSION" };
        var page = Page("Récap", saisieLignes: false);

        var r = session!.Resultat;
        var lignes = DetailPrixRevient.Lignes(r.Postes, saisie.Ateliers, 1, 1);
        Assert.Equal(r.Pra, lignes.Sum(l => l.Total));
        var atelier = Assert.Single(lignes, l => l.Libelle == "I IMPRESSION");
        Assert.True(atelier.Total > 0);
        page.WaitForAssertion(() => Assert.Contains("I IMPRESSION", page.Find(".detail-pra").TextContent));
        Assert.Equal(r.Pra.ToString("N2"), page.Find(".detail-pra tfoot td.nombre b").TextContent);
    }

    // Recette du 13/11 : grille en lecture par défaut : ni saisie des boîtes ni réponses des rubriques ; rappel du calcul
    [Fact]
    public void Fabrication_en_lecture_par_defaut_avec_le_rappel_du_calcul()
    {
        var page = Page("Fabrication", saisieLignes: false);

        Assert.Empty(page.FindAll("table.tableau-fabrication input"));
        Assert.Empty(page.FindAll(".reponse-rubrique"));
        Assert.Equal("1", Cellule(page, 0, N).TextContent.Trim());
        var rappel = page.Find("dl.rappel-element").TextContent;
        Assert.Contains("Gâche fixe", rappel);
        Assert.Contains("Tours", rappel);

        Changer(page.Find(".barre-fabrication label.interrupteur input"), true);
        Assert.NotEmpty(page.FindAll("table.tableau-fabrication input.saisie-boite"));
        Assert.NotEmpty(page.FindAll(".reponse-rubrique input"));
    }

    // Recette du 13/11 : commentaire de chaque ligne (DDCOMF, 10 caractères) : saisi, signalé modifié, écrit à l'enregistrement
    [Fact]
    public void Commentaire_de_ligne_saisi_et_ecrit()
    {
        var page = Page("Fabrication");

        Changer(Cellule(page, 0, 12).QuerySelector("input")!, "  Calage spécial  ");

        Assert.Equal("Calage spé", Element.LignesImpression[0].Commentaire);
        Assert.Contains("modifie", Cellule(page, 0, 12).ClassName);
        Assert.Equal(1, session!.NombreModifications);
        var ecrites = session.Ecriture().Lignes;
        Assert.Equal("Calage spé", ecrites.Single(l => l.Ligne == 1).Commentaire);
        Assert.All(ecrites.Where(l => l.Ligne != 1), l => Assert.Null(l.Commentaire));   // lignes inchangées : DDCOMF non réécrit
    }

    // Recette du 25/11 (Dennis) : en lecture, lignes classées par type (matières, opérations, sous-traitance) sans les rubriques,
    // et seulement celles qui ont une valeur (la ligne dont l'opération n'existe plus vaut 0 : masquée)
    [Fact]
    public void Fabrication_en_lecture_par_type_sans_les_lignes_a_zero()
    {
        var page = Page("Fabrication", saisieLignes: false);

        Assert.Equal(["Opérations"], page.FindAll("tr.ligne-groupe").Select(g => g.TextContent.Trim()));
        Assert.Equal(["P1001", "PEL002"], Lignes(page).Select(l => l.QuerySelectorAll("td")[1].TextContent.Trim()));

        Changer(page.Find(".barre-fabrication label.interrupteur input"), true);
        Assert.Equal(3, Lignes(page).Count);   // en saisie : toutes les lignes, par rubrique
    }

    // Recette du 26/11 (Dennis) : clic droit sur une ligne de fabrication : menu Modifier (comme le double clic), Supprimer,
    // Exporter vers Excel ; en lecture comme en saisie. Recette du 30/11 : lignes d'impression comprises, suppression confirmée
    private void MenuLigne(IRenderedComponent<PageSaisieDevis> page, int ligne)
    {
        Lignes(page)[ligne].ContextMenu();
        Traiter();
    }

    private static IReadOnlyList<IElement> EntreesMenu(IRenderedComponent<PageSaisieDevis> page) => page.FindAll("ul.menu-contextuel li");

    [Fact]
    public async Task Clic_droit_menu_de_la_ligne_supprimer()
    {
        var page = Page("Fabrication", saisieLignes: false);
        Assert.NotNull(page.Find("table.tableau-fabrication").GetAttribute("data-menu-propre"));

        MenuLigne(page, 1);   // PEL002

        Assert.Equal(["✏ Modifier la ligne…", "✕ Supprimer la ligne", "📊 Exporter vers Excel"],
            EntreesMenu(page).Select(li => li.TextContent.Trim()));
        Assert.NotNull(EntreesMenu(page)[2].GetAttribute("data-export-excel"));
        Clic(EntreesMenu(page)[1]);

        // Recette du 30/11 : confirmation de la suppression ; refusée, la ligne reste
        Assert.Empty(page.FindAll("ul.menu-contextuel"));
        page.WaitForAssertion(() => Assert.StartsWith("Supprimer la ligne", Dialogues.Courante?.Message));
        await page.InvokeAsync(() => Dialogues.Repondre(false));
        Traiter();
        Assert.Equal(2, Lignes(page).Count);
        MenuLigne(page, 1);
        Clic(EntreesMenu(page)[1]);
        page.WaitForAssertion(() => Assert.NotNull(Dialogues.Courante));
        await page.InvokeAsync(() => Dialogues.Repondre(true));
        Traiter();

        Assert.Equal(["P1001"], Lignes(page).Select(l => l.QuerySelectorAll("td")[1].TextContent.Trim()));
        Assert.Equal(2, Element.EtapesProcess[0].RubriquesChoisies[0].LignesFabrication.Count + Element.LignesImpression.Count);
        Assert.Contains(page.FindAll(".barre-fabrication"), b => b.TextContent.Contains("1 ligne(s) ajoutée(s) ou supprimée(s)"));
    }

    [Fact]
    public void Clic_droit_menu_de_la_ligne_modifier_comme_le_double_clic()
    {
        var page = Page("Fabrication", saisieLignes: false);

        MenuLigne(page, 1);
        Clic(EntreesMenu(page)[0]);

        Assert.Empty(page.FindAll("ul.menu-contextuel"));
        Assert.Contains("✎ Ligne de fabrication", page.Find(".fenetre-ligne-fabrication .titre-fenetre").TextContent);
    }

    [Fact]
    public async Task Clic_droit_ligne_d_impression_modifiable_et_supprimable()
    {
        var page = Page("Fabrication");

        // Recette du 30/11 (Dennis) : les lignes d'impression se modifient et se suppriment aussi
        MenuLigne(page, 0);   // roulage P1 (ligne d'impression)
        var entrees = EntreesMenu(page);
        Assert.DoesNotContain("inactif", entrees[0].ClassName);
        Assert.DoesNotContain("inactif", entrees[1].ClassName);

        Clic(entrees[1]);
        page.WaitForAssertion(() => Assert.Contains("ligne d'impression", Dialogues.Courante?.Message));
        await page.InvokeAsync(() => Dialogues.Repondre(true));
        Traiter();
        Assert.Empty(Element.LignesImpression);
    }

    [Fact]
    public void Fabrication_lignes_d_impression_puis_rubriques_avec_leurs_questions()
    {
        var page = Page("Fabrication");

        var groupes = page.FindAll("tr.ligne-groupe").Select(g => g.TextContent).ToList();
        Assert.Equal("Impression", groupes[0].Trim());
        Assert.Contains("410 Pelliculage", groupes[1]);
        Assert.Contains("étape FAC", groupes[1]);
        Assert.Contains("Nombre de faces", groupes[1]);

        Assert.Equal(3, Lignes(page).Count);
        // Recette du 30/11 : la ligne d'impression a aussi son bouton ✕ de suppression (en saisie des lignes)
        Assert.Equal(["Opération", "P1001", "RO"], new[] { 0, 1, 3 }.Select(c => Cellule(page, 0, c).TextContent.Replace("✕", "").Trim()));
        Assert.Equal("PEL002", Cellule(page, 1, 1).TextContent.Trim());
    }

    // Recette du 01/12 (Dennis) : ruban sur la ligne sélectionnée (clic, puis clic droit sur une autre)
    [Fact]
    public void Ligne_selectionnee_montree_par_un_ruban()
    {
        var page = Page("Fabrication");
        Assert.Empty(page.FindAll("tr.ligne-selectionnee"));

        Clic(Lignes(page)[1]);
        Assert.Contains("ligne-selectionnee", Lignes(page)[1].ClassName);

        MenuLigne(page, 0);
        Assert.Contains("ligne-selectionnee", Lignes(page)[0].ClassName);
        Assert.DoesNotContain("ligne-selectionnee", Lignes(page)[1].ClassName);
    }

    [Fact]
    public void Fabrication_boites_saisissables_selon_la_regle_de_calcul()
    {
        var page = Page("Fabrication");

        Assert.NotNull(Cellule(page, 0, N).QuerySelector("input"));
        Assert.NotNull(Cellule(page, 0, C).QuerySelector("input"));
        Assert.Equal("—", Cellule(page, 0, T).TextContent.Trim());          // temps : pas utilisé par la règle
        // Nombre donné par la réponse 1 de la rubrique : affiché, non saisissable
        Assert.Contains("boite-reponse", Cellule(page, 1, N).ClassName);
        Assert.Null(Cellule(page, 1, N).QuerySelector("input"));
        Assert.Equal("Donnée par la réponse 1 de la rubrique", Cellule(page, 1, N).GetAttribute("title"));
    }

    // Opération absente du paramétrage : ligne grisée, ni référence ni désignation, signalée par le calcul
    [Fact]
    public void Fabrication_ligne_sans_reference_grisee()
    {
        var page = Page("Fabrication");

        Assert.Contains("ligne-inactive", Lignes(page)[2].ClassName);
        Assert.Equal("?", Cellule(page, 2, 1).TextContent.Trim());
        Assert.Equal("(non codée)", Cellule(page, 2, 2).TextContent.Trim());
        Assert.Contains(session!.Resultat.Anomalies, a => a.Contains("ligne 3") && a.Contains("sans référence au paramétrage"));
    }

    // Recette du 26/11 : une ligne modifiée à la main est écrite « forcée » (DDMDIF = '*', TNMDIF de DEV100) : à la réouverture,
    // ses tableaux ne remplacent plus la valeur saisie (sinon la modification semblait perdue après l'enregistrement)
    [Fact]
    public void Ligne_modifiee_a_la_main_ecrite_forcee()
    {
        var page = Page("Fabrication");

        Changer(Cellule(page, 0, C).QuerySelector("input")!, "4000");

        var ecrites = session!.Ecriture().Lignes;
        Assert.True(ecrites.Single(l => l.Ligne == 1).Forcee);
        Assert.All(ecrites.Where(l => l.Ligne != 1), l => Assert.False(l.Forcee));
    }

    [Fact]
    public void Fabrication_cadence_saisie_puis_remise_a_l_origine()
    {
        var page = Page("Fabrication");
        ColonnesAttendues(page);
        var avant = Cellule(page, 0, Resultat).TextContent.Trim();

        Changer(Cellule(page, 0, C).QuerySelector("input")!, "4000");

        Assert.Equal(4000m, Element.LignesImpression[0].Cadence);
        Assert.Contains("modifie", Cellule(page, 0, C).ClassName);
        Assert.Equal("Valeur d'origine : 8000 (saisie)", Cellule(page, 0, C).GetAttribute("title"));
        Assert.Equal(1, session!.NombreModifications);
        Assert.NotEqual(avant, Cellule(page, 0, Resultat).TextContent.Trim());     // résultat de la ligne recalculé

        Changer(Cellule(page, 0, C).QuerySelector("input")!, "8000");

        Assert.DoesNotContain("modifie", Cellule(page, 0, C).ClassName);
        Assert.Equal(0, session.NombreModifications);
        Assert.Equal(avant, Cellule(page, 0, Resultat).TextContent.Trim());
    }

    [Fact]
    public void Fabrication_reponse_de_rubrique_acceptee()
    {
        var page = Page("Fabrication");
        ColonnesAttendues(page);
        var avant = Cellule(page, 1, Resultat).TextContent.Trim();
        var reponse = page.Find("label.reponse-rubrique input");

        Changer(reponse, "2");

        Assert.Equal(2m, session!.Devis.Elements[0].EtapesProcess[0].RubriquesChoisies[0].Reponses[0]);
        Assert.Equal("2", Cellule(page, 1, N).TextContent.Trim());           // nombre de la ligne donné par la réponse
        Assert.NotEqual(avant, Cellule(page, 1, Resultat).TextContent.Trim());
        var label = page.Find("label.reponse-rubrique");
        Assert.Contains("modifie", label.ClassName);
        Assert.Equal("Réponse d'origine : 1", label.GetAttribute("title"));
        Assert.Equal(1, session.NombreModifications);
    }

    [Fact]
    public void Fabrication_reponse_hors_bornes_refusee()
    {
        var page = Page("Fabrication");

        Changer(page.Find("label.reponse-rubrique input"), "3");

        Assert.Contains(Notifications.Liste, n => n.Genre == "erreur"
            && n.Message == "Nombre de faces : réponse supérieure à la borne maximale 2 (27)");
        Assert.Equal(1m, session!.Devis.Elements[0].EtapesProcess[0].RubriquesChoisies[0].Reponses[0]);
        Assert.Equal(0, session.NombreModifications);
    }
}

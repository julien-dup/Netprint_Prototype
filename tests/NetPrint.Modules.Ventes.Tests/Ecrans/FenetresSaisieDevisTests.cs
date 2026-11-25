using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Ecrans.Devis;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Fenêtres de la saisie du devis : papier (sorte, sous-sorte, fichier papier, non codé, sans papier), rubriques (choix,
// questionnaire, contrôles), texte libre, coefficients prix (F14) et marges par poste (F17). Les fenêtres ne connaissent pas
// la session : la page leur passe les lectures et les contrôles, simulés ici.
public sealed class FenetresSaisieDevisTests : ContexteEcran
{
    private static IElement Bouton<T>(IRenderedComponent<T> ecran, string texte) where T : IComponent =>
        ecran.FindAll("button").Single(b => b.TextContent.Trim().EndsWith(texte, StringComparison.Ordinal));

    // ---------- Papier ----------

    private static readonly Sorte Couche = new() { code = "CO", nom = "Couché" };
    private static readonly Sorte Offset = new() { code = "OF", nom = "Offset" };
    private static readonly Sorte SansPapier = new() { code = "*", nom = "Sans papier" };

    private static readonly SousSorte[] SousSortes =
    [
        new() { code = "BR", nom = "Brillant", sorte = Couche }, new() { code = "MA", nom = "Mat", sorte = Couche },
        new() { code = "BL", nom = "Blanc", sorte = Offset }, new() { code = "*", nom = "", sorte = SansPapier },
    ];

    private static PapierCatalogue Papier(int code, string sorte, string sousSorte, int grammage) =>
        new(code, sorte, sousSorte, "", "F", grammage, "BLA", 650, 920, 0, "KG", 0, 1.5m, "", 0, "", "O", 0, "", "O");

    private static ElementDevis Element(string sorte = "CO", string sousSorte = "BR", int grammage = 135, int code = 1001) =>
        new() { Id = 1, Designation = "Couverture", Sorte = sorte, SousSorte = sousSorte, CodePapier = code, support = new SupportDevis { grammage = grammage } };

    private IRenderedComponent<FenetrePapier> FenetrePapier(ElementDevis element, Func<string, string, Task<List<PapierCatalogue>>> lire,
        Func<ChoixPapier, string?>? choisir = null, Action? fermer = null)
    {
        var f = Render<FenetrePapier>(p => p
            .Add(x => x.Element, element).Add(x => x.SousSortes, SousSortes).Add(x => x.LirePapiers, lire)
            .Add(x => x.OnChoisir, choisir ?? (_ => null)).Add(x => x.OnFermer, () => fermer?.Invoke()));
        f.WaitForAssertion(() => Assert.Empty(f.FindAll(".chargement")));
        return f;
    }

    private static IElement SaisieSorte(IRenderedComponent<FenetrePapier> f) => f.Find("input[list=sortes-papier]");
    private static IElement SaisieSousSorte(IRenderedComponent<FenetrePapier> f) => f.Find("input[list=sous-sortes-papier]");

    private static async Task<List<PapierCatalogue>> Catalogue(string sorte, string sousSorte)
    {
        await Task.Yield();
        return sorte == "CO" && sousSorte == "BR"
            ? [Papier(1001, "CO", "BR", 135), Papier(1002, "CO", "BR", 170)]
            : sorte == "CO" && sousSorte == "MA" ? [Papier(2001, "CO", "MA", 135)] : [Papier(3001, sorte, sousSorte, 135)];
    }

    [Fact]
    public void Papier_ouvre_le_fichier_du_papier_actuel_filtre_par_grammage()
    {
        var lus = new List<string>();
        var f = FenetrePapier(Element(), (so, ss) => { lus.Add($"{so}/{ss}"); return Catalogue(so, ss); });

        Assert.Equal(["CO/BR"], lus);
        var lignes = f.FindAll(".grille-papiers tbody tr");
        Assert.Equal("1001", Assert.Single(lignes).QuerySelector("td")!.TextContent);
        Assert.Contains("selection", lignes[0].ClassName);
        Assert.Contains("code 1001", f.Find("p.aide").TextContent);

        Changer(f.Find("input[title], .filtres-papier input[type=number]"), "0");
        Assert.Equal(2, f.FindAll(".grille-papiers tbody tr").Count);
    }

    [Fact]
    public void Papier_choisir_une_ligne_ferme_la_fenetre()
    {
        ChoixPapier? choix = null;
        var fermee = false;
        var f = FenetrePapier(Element(), Catalogue, c => { choix = c; return null; }, () => fermee = true);

        Clic(f.Find(".grille-papiers tbody tr"));

        Assert.Equal(1001, choix?.Code?.Code);
        Assert.True(fermee);
    }

    [Fact]
    public void Papier_refuse_par_la_page_reste_ouverte_avec_le_message()
    {
        var fermee = false;
        var f = FenetrePapier(Element(), Catalogue, _ => "Papier refusé par la machine (1664)", () => fermee = true);

        Clic(f.Find(".grille-papiers tbody tr"));

        Assert.Equal("⚠ Papier refusé par la machine (1664)", f.Find("p.erreur").TextContent.Trim());
        Assert.False(fermee);
    }

    [Fact]
    public void Papier_changer_de_sorte_propose_sa_seule_sous_sorte()
    {
        var lus = new List<string>();
        var f = FenetrePapier(Element(), (so, ss) => { lus.Add($"{so}/{ss}"); return Catalogue(so, ss); });

        Changer(SaisieSorte(f), "OF");
        f.WaitForAssertion(() => Assert.Equal("3001", f.Find(".grille-papiers tbody td").TextContent));

        Assert.Equal(["CO/BR", "OF/BL"], lus);
        Assert.Equal("BL · Blanc", SaisieSousSorte(f).GetAttribute("value"));
    }

    // Sorte changée pendant la lecture (nouvelle sorte à plusieurs sous-sortes : aucune lecture) : la réponse tardive de
    // l'ancienne sous-sorte ne s'affiche pas
    [Fact]
    public void Papier_lecture_abandonnee_quand_la_sorte_change()
    {
        var lente = new TaskCompletionSource<List<PapierCatalogue>>();
        var f = FenetrePapier(Element("OF", "BL"), (so, ss) => so == "CO" && ss == "MA" ? lente.Task : Catalogue(so, ss));

        Changer(SaisieSorte(f), "CO");
        Changer(SaisieSousSorte(f), "MA");
        Changer(SaisieSorte(f), "OF");
        Changer(SaisieSorte(f), "CO");     // plusieurs sous-sortes : pas de lecture
        f.InvokeAsync(() => lente.SetResult([Papier(2001, "CO", "MA", 135)]));
        Traiter();

        Assert.Empty(f.FindAll(".grille-papiers"));
        Assert.Empty(f.FindAll(".chargement"));
    }

    // Sous-sorte changée deux fois de suite : la lecture lente de la première ne remplace pas la liste de la seconde
    [Fact]
    public void Papier_une_reponse_tardive_d_une_autre_sous_sorte_est_ignoree()
    {
        var lente = new TaskCompletionSource<List<PapierCatalogue>>();
        var f = FenetrePapier(Element(), (so, ss) => ss == "MA" ? lente.Task : Catalogue(so, ss));

        Changer(SaisieSousSorte(f), "MA");
        Changer(SaisieSousSorte(f), "BR");
        f.WaitForAssertion(() => Assert.Equal("1001", f.Find(".grille-papiers tbody td").TextContent));
        f.InvokeAsync(() => lente.SetResult([Papier(2001, "CO", "MA", 135)]));
        Traiter();

        Assert.Equal("1001", f.Find(".grille-papiers tbody td").TextContent);
        Assert.Equal("BR · Brillant", SaisieSousSorte(f).GetAttribute("value"));
    }

    // Recette du 13/11 : sorte et sous-sorte saisies : libellé de la liste, code, ou mots du nom s'ils ne désignent qu'une valeur
    [Fact]
    public void Papier_sorte_et_sous_sorte_saisies_par_code_ou_par_le_nom()
    {
        var lus = new List<string>();
        var f = FenetrePapier(Element(), (so, ss) => { lus.Add($"{so}/{ss}"); return Catalogue(so, ss); });

        Assert.Equal(["CO · Couché", "OF · Offset"], f.FindAll("#sortes-papier option").Select(o => o.GetAttribute("value")));
        Changer(SaisieSousSorte(f), "mat");
        f.WaitForAssertion(() => Assert.Equal("2001", f.Find(".grille-papiers tbody td").TextContent));
        Assert.Equal("MA · Mat", SaisieSousSorte(f).GetAttribute("value"));

        Changer(SaisieSorte(f), "of");
        f.WaitForAssertion(() => Assert.Equal("3001", f.Find(".grille-papiers tbody td").TextContent));
        Assert.Equal(["CO/BR", "CO/MA", "OF/BL"], lus);
    }

    // Même sorte retapée : rien ne change (sous-sorte et liste gardées), libellé réaffiché
    [Fact]
    public void Papier_meme_sorte_retapee_ne_change_rien()
    {
        var lus = new List<string>();
        var f = FenetrePapier(Element(), (so, ss) => { lus.Add($"{so}/{ss}"); return Catalogue(so, ss); });

        Changer(SaisieSorte(f), "co");

        Assert.Equal(["CO/BR"], lus);
        Assert.Equal("CO · Couché", SaisieSorte(f).GetAttribute("value"));
        Assert.Equal("BR · Brillant", SaisieSousSorte(f).GetAttribute("value"));
        Assert.Single(f.FindAll(".grille-papiers tbody tr"));
    }

    [Theory]
    [InlineData("zzz", "⚠ Sorte « zzz » inconnue.")]
    [InlineData("o", "⚠ Sorte « o » : 2 réponses, précisez ou choisissez dans la liste.")]
    public void Papier_sorte_saisie_inconnue_ou_ambigue_refusee(string saisie, string message)
    {
        var f = FenetrePapier(Element(), Catalogue);

        Changer(SaisieSorte(f), saisie);

        Assert.Equal(message, f.Find("p.erreur").TextContent.Trim());
        Assert.Equal("CO · Couché", SaisieSorte(f).GetAttribute("value"));   // sorte précédente gardée
        Assert.Single(f.FindAll(".grille-papiers tbody tr"));
    }

    [Fact]
    public void Papier_erreur_de_lecture_du_fichier()
    {
        var f = FenetrePapier(Element(), (_, _) => Task.FromException<List<PapierCatalogue>>(new InvalidOperationException("SQL0913")));

        Assert.Equal("⚠ Lecture du fichier papier impossible : SQL0913", f.Find("p.erreur").TextContent.Trim());
    }

    [Fact]
    public void Papier_non_code_et_sans_papier()
    {
        var choix = new List<ChoixPapier>();
        var f = FenetrePapier(Element(), Catalogue, c => { choix.Add(c); return null; });

        // Recette du 25/11 : « Papier non codé » est un bouton qui ouvre les zones ; épaisseur saisie
        Assert.Empty(f.FindAll("div.papier-non-code"));
        Clic(f.FindAll("button").Single(b => b.TextContent.Contains("Papier non codé (999999)")));
        IElement NonCode(int i) => f.Find("div.papier-non-code").QuerySelectorAll("input[type=number]")[i];
        Changer(NonCode(0), "150");    // grammage
        Changer(NonCode(1), "14");     // épaisseur
        Changer(NonCode(2), "700");    // laize
        Changer(NonCode(4), "2.1");    // prix
        Clic(Bouton(f, "Prendre ce papier non codé"));
        Clic(Bouton(f, "Sans papier"));

        var nc = choix[0].NonCode!;
        Assert.Equal(("CO", "BR", 150, 700m, 2.1m, 14m), (nc.Sorte, nc.SousSorte, nc.Grammage, nc.Laize, nc.Prix, nc.Epaisseur));
        Assert.True(choix[1].SansPapier);
    }

    // Recette du 25/11 (Dennis) : « Élément sans papier » dans le papier non codé : grammage et format obligatoires, sorte « * »
    [Fact]
    public void Papier_element_sans_papier_avec_grammage_et_format()
    {
        var choix = new List<ChoixPapier>();
        var f = FenetrePapier(Element(), Catalogue, c => { choix.Add(c); return null; });
        Clic(f.FindAll("button").Single(b => b.TextContent.Contains("Papier non codé (999999)")));

        Changer(f.Find("div.papier-non-code input[type=checkbox]"), true);
        Assert.DoesNotContain("Sorte et sous-sorte choisies", f.Find("div.papier-non-code").TextContent);
        IElement Zone(int i) => f.Find("div.papier-non-code").QuerySelectorAll("input[type=number]")[i];
        Changer(Zone(0), "0");                                  // grammage absent : refusé
        Clic(Bouton(f, "Valider l'élément sans papier"));
        Assert.Contains("grammage et le format", f.Find("p.erreur").TextContent);
        Assert.Empty(choix);

        Changer(Zone(0), "160");    // grammage
        Changer(Zone(2), "200");    // laize (hauteur vide : bobine)
        Clic(Bouton(f, "Valider l'élément sans papier"));

        Assert.True(choix.Single().SansPapier);
        Assert.Equal((160, 200m), (choix[0].NonCode!.Grammage, choix[0].NonCode!.Laize));
    }

    // ---------- Rubriques ----------

    private static Rubrique Rubrique(int code, string nom, params QuestionDefinition[] questions) => new()
    {
        Id = code, Nom = nom,
        Question1 = questions.ElementAtOrDefault(0)!, Question2 = questions.ElementAtOrDefault(1)!,
        Question3 = questions.ElementAtOrDefault(2)!, Question4 = questions.ElementAtOrDefault(3)!, Question5 = questions.ElementAtOrDefault(4)!,
    };

    private static readonly QuestionDefinition NombreDePlis = new() { Libelle = "Nombre de plis", reponseObligatoire = true, ReponseParDefaut = 2, BorneMini = 1, BorneMaxi = 6 };

    private static readonly CaseRubrique[] Cases =
    [
        new(510, "Vernis", Choisie: true, ParDefaut: true, HorsTableau: false, Rubrique(510, "Vernis")),
        new(620, "Pliage", Choisie: false, ParDefaut: false, HorsTableau: false, Rubrique(620, "Pliage", NombreDePlis)),
        new(630, "Massicot", Choisie: false, ParDefaut: false, HorsTableau: false, Rubrique(630, "Massicot")),
    ];

    // Contrôle des réponses de la page : bornes de la question
    private static string? Bornes(Rubrique r, int i, decimal v) =>
        RubriquesDevis.Questions(r)[i] is { Libelle: not null } q && (v < q.BorneMini || v > q.BorneMaxi) ? $"Réponse hors bornes ({q.BorneMini:0} à {q.BorneMaxi:0})" : null;

    private IRenderedComponent<FenetreRubriques> FenetreRubriques(
        Func<IReadOnlyCollection<int>, IReadOnlyList<RubriqueAjoutee>, string?> valider, Func<IReadOnlyCollection<int>, string?>? controler = null,
        Action? fermer = null) =>
        Render<FenetreRubriques>(p => p
            .Add(x => x.Titre, "1 · Couverture").Add(x => x.Cases, Cases)
            .Add(x => x.ControlerChoix, controler ?? (_ => null)).Add(x => x.ControlerReponse, Bornes)
            .Add(x => x.OnValider, valider).Add(x => x.OnFermer, () => fermer?.Invoke()));

    private static IElement Case(IRenderedComponent<FenetreRubriques> f, int code) =>
        f.FindAll(".case-rubrique").Single(c => c.QuerySelector(".code")!.TextContent == code.ToString()).QuerySelector("input")!;

    // Recette du 13/11 : réponse « (F4) » (code de recherche) choisie dans la liste des matières : code, libellé ou nom
    [Fact]
    public void Rubriques_reponse_F4_choisie_dans_les_matieres_du_code_de_recherche()
    {
        var typeFilm = new QuestionDefinition { Libelle = "TYPE DE FILM (F4)", reponseObligatoire = true, BorneMini = 0, BorneMaxi = 999999, codeRecherche = "FILM" };
        var dorure = Rubrique(1109, "FILM DORURE", typeFilm);
        IReadOnlyList<RubriqueAjoutee>? ajoutees = null;
        string? recherche = null;
        var f = Render<FenetreRubriques>(p => p
            .Add(x => x.Titre, "1 · Couverture").Add(x => x.Cases, [new CaseRubrique(1109, "FILM DORURE", Choisie: false, ParDefaut: false, HorsTableau: false, dorure)])
            .Add(x => x.ControlerChoix, _ => null).Add(x => x.ControlerReponse, (_, i, v) => i == 0 && v == 0 ? "réponse obligatoire (25)" : null)
            .Add(x => x.MatieresDeRecherche, c => { recherche = c; return [(611, "OR BRILLANT"), (612, "ARGENT MAT")]; })
            .Add(x => x.OnValider, (_, a) => { ajoutees = a; return null; }));

        Changer(Case(f, 1109), true);
        Clic(f.Find("button.bouton-principal"));
        var saisie = f.Find("input.reponse-matiere");
        Assert.Equal("FILM", recherche);
        Assert.Equal(["611 · OR BRILLANT", "612 · ARGENT MAT"], f.FindAll($"#{saisie.GetAttribute("list")} option").Select(o => o.GetAttribute("value")));

        Changer(saisie, "argent");
        Assert.Equal("612 · ARGENT MAT", f.Find("input.reponse-matiere").GetAttribute("value"));
        Clic(f.Find("button.bouton-principal"));

        Assert.Equal(612m, Assert.Single(ajoutees!).Reponses[0]);
    }

    // Revue du 17/11 : la liste de suggestions ne montrait que la réponse choisie ; « ⋯ » (F4) ouvre la liste entière des
    // matières du code de recherche
    [Fact]
    public async Task Rubriques_reponse_F4_choisie_par_la_fenetre_de_choix()
    {
        var typeFilm = new QuestionDefinition { Libelle = "TYPE DE FILM (F4)", reponseObligatoire = true, BorneMini = 0, BorneMaxi = 999999, codeRecherche = "FILM " };
        var dorure = Rubrique(1109, "FILM DORURE", typeFilm);
        IReadOnlyList<RubriqueAjoutee>? ajoutees = null;
        var f = Render<FenetreRubriques>(p => p
            .Add(x => x.Titre, "1 · Couverture").Add(x => x.Cases, [new CaseRubrique(1109, "FILM DORURE", Choisie: false, ParDefaut: false, HorsTableau: false, dorure)])
            .Add(x => x.ControlerChoix, _ => null).Add(x => x.ControlerReponse, (_, _, _) => null)
            .Add(x => x.MatieresDeRecherche, _ => [(611, "OR BRILLANT"), (612, "ARGENT MAT")])
            .Add(x => x.OnValider, (_, a) => { ajoutees = a; return null; }));
        var fenetres = Services.GetRequiredService<NetPrint.Web.Commun.FenetresChoix>();

        Changer(Case(f, 1109), true);
        Clic(f.Find("button.bouton-principal"));
        Clic(f.Find("fieldset.questionnaire-rubrique button.bouton-liste"));
        f.WaitForAssertion(() => Assert.Equal(NetPrint.Noyau.ListesDeChoix.ListeChoix.MatiereRecherche, fenetres.Courante?.Liste));
        Assert.Equal("FILM", fenetres.Courante!.Parent);
        await f.InvokeAsync(() => fenetres.Courante!.Reponse.SetResult(
            new NetPrint.Noyau.ListesDeChoix.LigneChoix(["611"], ["611", "OR BRILLANT", "", ""])));

        f.WaitForAssertion(() => Assert.Equal("611 · OR BRILLANT", f.Find("input.reponse-matiere").GetAttribute("value")));
        Clic(f.Find("button.bouton-principal"));
        Assert.Equal(611m, Assert.Single(ajoutees!).Reponses[0]);
    }

    [Theory]
    [InlineData("611 · OR BRILLANT", 611)]
    [InlineData("612", 612)]
    [InlineData("or brill", 611)]
    [InlineData("a", null)]       // deux matières : refusée
    [InlineData("zinc", null)]    // inconnue : refusée
    [InlineData("", 0)]
    public void Rubriques_reponse_F4_lue(string saisie, int? attendu) =>
        Assert.Equal(attendu, ReponseMatiere.Lire(saisie, [(611, "OR BRILLANT"), (612, "ARGENT MAT")]).Valeur);

    [Fact]
    public void Rubriques_cases_cochees_selon_l_element()
    {
        var f = FenetreRubriques((_, _) => null);

        Assert.True(Case(f, 510).HasAttribute("checked"));
        Assert.False(Case(f, 620).HasAttribute("checked"));
        Assert.Equal("Valider", f.Find("button.bouton-principal").TextContent.Trim());
    }

    // Recette du 18/11 (Dennis) : élément sans rubrique : les rubriques ★ (proposées par défaut) sont cochées d'office
    [Fact]
    public void Rubriques_proposees_par_defaut_cochees_sur_un_element_sans_rubrique()
    {
        var f = Render<FenetreRubriques>(p => p
            .Add(x => x.Titre, "1 · Tirage")
            .Add(x => x.Cases, [Cases[0] with { Choisie = false }, Cases[1], Cases[2] with { ParDefaut = true }])
            .Add(x => x.ControlerChoix, _ => null).Add(x => x.ControlerReponse, Bornes)
            .Add(x => x.OnValider, (_, _) => null));

        Assert.True(Case(f, 510).HasAttribute("checked"));
        Assert.False(Case(f, 620).HasAttribute("checked"));
        Assert.True(Case(f, 630).HasAttribute("checked"));
    }

    [Fact]
    public void Rubriques_retirer_une_rubrique_valide_sans_questionnaire()
    {
        IReadOnlyCollection<int>? codes = null;
        var fermee = false;
        IReadOnlyList<RubriqueAjoutee>? ajoutees = null;
        var f = FenetreRubriques((c, a) => { (codes, ajoutees) = (c, a); return null; }, fermer: () => fermee = true);

        Changer(Case(f, 510), false);
        Changer(Case(f, 630), true);
        Clic(f.Find("button.bouton-principal"));

        Assert.Equal([630], codes!.Order());
        Assert.Equal(630, Assert.Single(ajoutees!).Code);   // rubrique sans question : ajoutée sans questionnaire
        Assert.True(fermee);
    }

    [Fact]
    public void Rubriques_ajout_avec_questions_passe_par_le_questionnaire()
    {
        IReadOnlyList<RubriqueAjoutee>? ajoutees = null;
        var f = FenetreRubriques((_, a) => { ajoutees = a; return null; });

        Changer(Case(f, 620), true);
        Assert.Equal("Suivant →", f.Find("button.bouton-principal").TextContent.Trim());
        Clic(f.Find("button.bouton-principal"));

        // Questionnaire : réponse par défaut proposée, une réponse hors bornes bloque
        var reponse = f.Find("fieldset.questionnaire-rubrique input");
        Assert.Equal("2", reponse.GetAttribute("value"));
        Changer(reponse, "9");
        Assert.Contains("en-erreur", f.Find("fieldset.questionnaire-rubrique label").ClassName);
        Clic(Bouton(f, "Valider"));
        Assert.Equal("⚠ Rubrique 620 : Réponse hors bornes (1 à 6)", f.Find("p.erreur[role=alert]").TextContent.Trim());
        Assert.Null(ajoutees);

        Changer(f.Find("fieldset.questionnaire-rubrique input"), "4");
        Clic(Bouton(f, "Valider"));
        Assert.Equal(620, Assert.Single(ajoutees!).Code);
        Assert.Equal(4m, ajoutees![0].Reponses[0]);
    }

    [Fact]
    public void Rubriques_retour_au_tableau_garde_les_reponses()
    {
        var f = FenetreRubriques((_, _) => null);
        Changer(Case(f, 620), true);
        Clic(f.Find("button.bouton-principal"));
        Changer(f.Find("fieldset.questionnaire-rubrique input"), "5");

        Clic(Bouton(f, "← Rubriques"));
        Assert.True(Case(f, 620).HasAttribute("checked"));
        Clic(f.Find("button.bouton-principal"));

        Assert.Equal("5", f.Find("fieldset.questionnaire-rubrique input").GetAttribute("value"));
    }

    // Revue du 17/11 : toutes les réponses des rubriques de l'élément sur un même écran (rubriques déjà choisies comprises)
    private IRenderedComponent<FenetreRubriques> FenetreReponses(RubriqueChoisie pliage, bool surReponses,
        Func<IReadOnlyList<ReponsesRubrique>, string?> validerReponses, Action? fermer = null) =>
        Render<FenetreRubriques>(p => p
            .Add(x => x.Titre, "1 · Couverture")
            .Add(x => x.Cases, [Cases[0], Cases[1] with { Choisie = true }, Cases[2]])
            .Add(x => x.Choisies, [new RubriqueChoisie { rubrique = Cases[0].Rubrique!, Reponses = new decimal[5] }, pliage])
            .Add(x => x.ReponseOrigine, (_, i) => i == 0 ? 2 : 0)
            .Add(x => x.ControlerChoix, _ => null).Add(x => x.ControlerReponse, Bornes)
            .Add(x => x.OnValider, (_, _) => null).Add(x => x.OnValiderReponses, validerReponses)
            .Add(x => x.SurReponses, surReponses).Add(x => x.OnFermer, () => fermer?.Invoke()));

    [Fact]
    public void Rubriques_reponses_des_rubriques_choisies_modifiables()
    {
        var pliage = new RubriqueChoisie { rubrique = Cases[1].Rubrique!, Reponses = [3, 0, 0, 0, 0] };
        IReadOnlyList<ReponsesRubrique>? modifiees = null;
        var fermee = false;
        var f = FenetreReponses(pliage, surReponses: true, r => { modifiees = r; return null; }, () => fermee = true);

        // Ouverture directe sur le questionnaire : seule la rubrique qui a des questions, réponse actuelle (≠ origine : signalée)
        var questionnaire = Assert.Single(f.FindAll("fieldset.questionnaire-rubrique"));
        Assert.Contains("620 Pliage", questionnaire.QuerySelector("legend")!.TextContent);
        Assert.Equal("3", questionnaire.QuerySelector("input")!.GetAttribute("value"));
        Assert.Contains("modifie", questionnaire.QuerySelector("label")!.ClassName);
        Assert.Contains("réponse d'origine : 2", questionnaire.QuerySelector("label")!.GetAttribute("title"));

        Changer(f.Find("fieldset.questionnaire-rubrique input"), "9");
        Clic(Bouton(f, "Valider"));
        Assert.Equal("⚠ Rubrique 620 : Réponse hors bornes (1 à 6)", f.Find("p.erreur[role=alert]").TextContent.Trim());
        Assert.Null(modifiees);

        Changer(f.Find("fieldset.questionnaire-rubrique input"), "5");
        Clic(Bouton(f, "Valider"));
        var m = Assert.Single(modifiees!);
        Assert.Same(pliage, m.Rubrique);
        Assert.Equal(5m, m.Reponses[0]);
        Assert.Equal(3m, pliage.Reponses[0]);   // la page applique (contrôle et nouveau calcul)
        Assert.True(fermee);
    }

    [Fact]
    public void Rubriques_bouton_reponses_depuis_le_tableau()
    {
        var pliage = new RubriqueChoisie { rubrique = Cases[1].Rubrique!, Reponses = [3, 0, 0, 0, 0] };
        var appelee = false;
        var f = FenetreReponses(pliage, surReponses: false, _ => { appelee = true; return null; });

        Assert.Empty(f.FindAll("fieldset.questionnaire-rubrique"));
        Assert.Equal("Valider", f.Find("button.bouton-principal").TextContent.Trim());
        Clic(Bouton(f, "Réponses →"));
        Assert.Single(f.FindAll("fieldset.questionnaire-rubrique"));

        Clic(Bouton(f, "Valider"));   // rien de modifié : réponses non réappliquées
        Assert.False(appelee);
    }

    [Fact]
    public void Rubriques_choix_refuse_par_le_controle()
    {
        var appliquee = false;
        var f = FenetreRubriques((_, _) => { appliquee = true; return null; }, _ => "Rubrique 630 non liée à la machine (1711)");

        Changer(Case(f, 630), true);
        Clic(f.Find("button.bouton-principal"));

        Assert.Equal("⚠ Rubrique 630 non liée à la machine (1711)", f.Find("p.erreur").TextContent.Trim());
        Assert.False(appliquee);
        Changer(Case(f, 630), false);
        Assert.Empty(f.FindAll("p.erreur"));
    }

    [Fact]
    public void Rubriques_annuler_n_applique_rien()
    {
        var appliquee = false;
        var fermee = false;
        var f = FenetreRubriques((_, _) => { appliquee = true; return null; }, fermer: () => fermee = true);

        Changer(Case(f, 510), false);
        Clic(Bouton(f, "Annuler"));

        Assert.True(fermee);
        Assert.False(appliquee);
    }

    // ---------- Texte libre ----------

    private IRenderedComponent<FenetreTexteLibre> FenetreTexte(IReadOnlyList<LigneTexteLibre> lignes, Action<List<LigneTexteLibre>> valider,
        int maximum = 50, Action? fermer = null) =>
        Render<FenetreTexteLibre>(p => p
            .Add(x => x.Titre, "Devis 14119/0/1").Add(x => x.Lignes, lignes).Add(x => x.Maximum, maximum)
            .Add(x => x.OnValider, valider).Add(x => x.OnFermer, () => fermer?.Invoke()));

    [Fact]
    public void Texte_libre_saisie_validee_sans_toucher_au_texte_d_origine()
    {
        var origine = new List<LigneTexteLibre> { new(1, "Livraison en deux fois", false) };
        List<LigneTexteLibre>? valide = null;
        var f = FenetreTexte(origine, l => valide = l);

        Assert.Equal(10, f.FindAll("tbody tr").Count);   // texte suivi de lignes vides
        Changer(f.FindAll("input.texte-ligne")[1], "Palettes filmées");
        Changer(f.FindAll("input[type=checkbox]")[1], true);
        Clic(Bouton(f, "Valider"));

        Assert.Equal("Livraison en deux fois", origine[0].Texte);
        Assert.Single(origine);
        Assert.Equal(("Palettes filmées", true), (valide![1].Texte, valide[1].Gras));
    }

    [Fact]
    public void Texte_libre_annuler_ne_valide_rien()
    {
        var origine = new List<LigneTexteLibre> { new(1, "Livraison en deux fois", false) };
        var valide = false;
        var fermee = false;
        var f = FenetreTexte(origine, _ => valide = true, fermer: () => fermee = true);

        Changer(f.FindAll("input.texte-ligne")[0], "Autre texte");
        Clic(Bouton(f, "Annuler"));

        Assert.True(fermee);
        Assert.False(valide);
        Assert.Equal("Livraison en deux fois", origine[0].Texte);
    }

    [Fact]
    public void Texte_libre_inserer_supprimer_et_maximum_de_lignes()
    {
        List<LigneTexteLibre>? valide = null;
        var f = FenetreTexte([new(1, "A", false), new(2, "B", false)], l => valide = l, maximum: 12);

        Clic(f.FindAll("button[title='Insérer une ligne au-dessus']")[1]);
        Clic(f.FindAll("button[title='Supprimer la ligne']")[0]);
        Assert.Equal(10, f.FindAll("tbody tr").Count);

        Clic(Bouton(f, "＋ 5 lignes"));
        Assert.Equal(12, f.FindAll("tbody tr").Count);   // bornées au maximum
        Assert.True(Bouton(f, "＋ 5 lignes").HasAttribute("disabled"));
        Assert.True(f.FindAll("button[title='Insérer une ligne au-dessus']")[0].HasAttribute("disabled"));

        Clic(Bouton(f, "Valider"));
        Assert.Equal(["", "B"], valide!.Take(2).Select(l => l.Texte));
    }

    [Fact]
    public void Texte_libre_ligne_trop_longue_tronquee()
    {
        List<LigneTexteLibre>? valide = null;
        var f = FenetreTexte([], l => valide = l);

        Changer(f.FindAll("input.texte-ligne")[0], new string('x', ElementsDevis.LongueurTexte + 10));
        Clic(Bouton(f, "Valider"));

        Assert.Equal(ElementsDevis.LongueurTexte, valide![0].Texte.Length);
    }

    // ---------- Coefficients prix (F14) ----------

    private static CoefficientsPrix Coefficients(string @base, params decimal[] coefs) =>
        new(@base, [.. coefs.Concat(Enumerable.Repeat(0m, CoefficientsPrix.Nombre - coefs.Length))]);

    private IRenderedComponent<FenetreCoefficientsPrix> FenetreCoefficients(CoefficientsPrix valeurs, Func<Task<CoefficientsPrix>> recharger,
        Func<string, IReadOnlyList<decimal>, string?> valider, Action? fermer = null) =>
        Render<FenetreCoefficientsPrix>(p => p
            .Add(x => x.Valeurs, valeurs).Add(x => x.Categorie, "DE").Add(x => x.Recharger, recharger)
            .Add(x => x.OnValider, valider).Add(x => x.OnFermer, () => fermer?.Invoke()));

    [Fact]
    public void Coefficients_saisis_et_valides()
    {
        (string Base, decimal[] Coefs)? valide = null;
        var fermee = false;
        var f = FenetreCoefficients(Coefficients("1", 1.2m, 1.35m), () => Task.FromResult(CoefficientsPrix.Vide),
            (b, c) => { valide = (b, [.. c]); return null; }, () => fermee = true);

        Assert.Equal("1.2", f.FindAll("tbody input")[0].GetAttribute("value"));
        Assert.Equal("", f.FindAll("tbody input")[2].GetAttribute("value"));
        Changer(f.FindAll("tbody input")[2], "1.5");
        Changer(f.Find("select"), "2");
        Clic(Bouton(f, "Valider"));

        Assert.Equal("2", valide!.Value.Base);
        Assert.Equal([1.2m, 1.35m, 1.5m], valide.Value.Coefs.Take(3));
        Assert.True(fermee);
    }

    [Fact]
    public void Coefficients_refuses_par_la_page_restent_affiches()
    {
        var fermee = false;
        var f = FenetreCoefficients(Coefficients("1", 1.2m), () => Task.FromResult(CoefficientsPrix.Vide),
            (_, _) => "Coefficient 3 : 0 à 9,999", () => fermee = true);

        Changer(f.FindAll("tbody input")[2], "12");
        Clic(Bouton(f, "Valider"));

        Assert.Equal("⚠ Coefficient 3 : 0 à 9,999", f.Find("p.erreur").TextContent.Trim());
        Assert.False(fermee);
    }

    [Fact]
    public void Coefficients_recharger_reprend_ceux_de_la_categorie()
    {
        var lecture = new TaskCompletionSource<CoefficientsPrix>();
        var f = FenetreCoefficients(Coefficients("1", 1.2m), () => lecture.Task, (_, _) => null);

        Clic(Bouton(f, "Recharger"));
        Assert.True(Bouton(f, "Recharger").HasAttribute("disabled"));
        f.InvokeAsync(() => lecture.SetResult(Coefficients("2", 1.1m, 1.25m)));

        f.WaitForAssertion(() => Assert.Equal("1.1", f.FindAll("tbody input")[0].GetAttribute("value")));
        Assert.Equal("1.25", f.FindAll("tbody input")[1].GetAttribute("value"));
        Assert.Equal("2", f.Find("select").GetAttribute("value"));
        Assert.False(Bouton(f, "Recharger").HasAttribute("disabled"));
    }

    [Fact]
    public void Coefficients_erreur_au_rechargement()
    {
        var f = FenetreCoefficients(Coefficients("1", 1.2m),
            () => Task.FromException<CoefficientsPrix>(new InvalidOperationException("SQL0913")), (_, _) => null);

        Clic(Bouton(f, "Recharger"));

        f.WaitForAssertion(() => Assert.Equal("⚠ Lecture des coefficients de la catégorie impossible : SQL0913", f.Find("p.erreur").TextContent.Trim()));
        Assert.Equal("1.2", f.FindAll("tbody input")[0].GetAttribute("value"));
    }

    [Fact]
    public void Coefficients_base_enregistree_inconnue_proposee_telle_quelle()
    {
        var f = FenetreCoefficients(Coefficients("7", 1.2m), () => Task.FromResult(CoefficientsPrix.Vide), (_, _) => null);

        Assert.Contains(f.FindAll("option"), o => o.GetAttribute("value") == "7" && o.TextContent.Contains("valeur enregistrée"));
    }

    // ---------- Marges par poste (F17) ----------

    private static List<LigneMarge> Postes() =>
    [
        new() { Code = "MAT", Libelle = "Matières", Quantite = 0, PrQuantite = 100m, PrMillePlus = 10m, Coef = 20m },
        new() { Code = "PAP", Libelle = "Papiers", Quantite = 500m, PrQuantite = 200m, PrMillePlus = 20m, Coef = 10m },
    ];

    private static TotauxMarges Totaux(IEnumerable<LigneMarge> lignes)
    {
        var l = lignes.ToList();
        var pv = l.Sum(x => x.Valeur);
        return new TotauxMarges(l.Sum(x => x.PrQuantite), pv, l.Sum(x => x.ValeurMillePlus), pv, 0m);
    }

    private IRenderedComponent<FenetreMargesPostes> FenetreMarges(List<LigneMarge> lignes, Func<List<LigneMarge>, string?> valider, Action? fermer = null) =>
        Render<FenetreMargesPostes>(p => p
            .Add(x => x.Lignes, lignes).Add(x => x.Totaux, Totaux).Add(x => x.OnValider, valider).Add(x => x.LibelleUnite, "le mille")
            .Add(x => x.OnFermer, () => fermer?.Invoke()));

    [Fact]
    public void Marges_le_coefficient_change_la_valeur_et_le_total()
    {
        var postes = Postes();
        List<LigneMarge>? validees = null;
        var f = FenetreMarges(postes, l => { validees = l; return null; });

        Assert.Equal("340,00", f.FindAll("tfoot th")[4].TextContent);   // 100 × 1,20 + 200 × 1,10
        Changer(f.FindAll("tbody input")[1], "50");
        Assert.Equal("300,00", f.FindAll("tbody tr")[1].QuerySelectorAll("td")[4].TextContent);
        Assert.Equal("420,00", f.FindAll("tfoot th")[4].TextContent);

        Clic(Bouton(f, "Valider"));
        Assert.Equal(50m, validees![1].Coef);
        Assert.Equal(10m, postes[1].Coef);   // lignes de la page inchangées tant que la page n'a pas appliqué
    }

    [Fact]
    public void Marges_refusees_par_la_page_restent_ouvertes()
    {
        var fermee = false;
        var f = FenetreMarges(Postes(), _ => "Coefficient de marge : -99,99 à 999,99", () => fermee = true);

        Changer(f.FindAll("tbody input")[0], "-150");
        Clic(Bouton(f, "Valider"));

        Assert.Equal("⚠ Coefficient de marge : -99,99 à 999,99", f.Find("p.erreur").TextContent.Trim());
        Assert.False(fermee);
    }

    [Fact]
    public void Marges_annuler_ne_reporte_rien()
    {
        var validee = false;
        var fermee = false;
        var f = FenetreMarges(Postes(), _ => { validee = true; return null; }, () => fermee = true);

        Changer(f.FindAll("tbody input")[0], "35");
        Clic(Bouton(f, "Annuler"));

        Assert.True(fermee);
        Assert.False(validee);
    }

    // ---------- Frais annexes (F18) ----------

    private IRenderedComponent<FenetreFraisAnnexes> FenetreFrais(IReadOnlyList<LigneFrais> lignes,
        Func<CriteresArticleFrais, Task<List<ArticleFrais>>>? rechercher = null, Func<List<LigneFrais>, Task<string?>>? valider = null,
        Func<string, Task<string?>>? designation = null) =>
        Render<FenetreFraisAnnexes>(p => p
            .Add(x => x.Lignes, lignes).Add(x => x.OnValider, valider ?? (_ => Task.FromResult<string?>(null)))
            .Add(x => x.RechercherArticles, rechercher).Add(x => x.LireDesignation, designation)
            .Add(x => x.ClientGeneral, 411100).Add(x => x.ClientCompte, 376));

    private static IElement Ligne(IRenderedComponent<FenetreFraisAnnexes> f, int n) => f.Find("table.grille-frais tbody").QuerySelectorAll("tr")[n];

    [Fact]
    public void Frais_prix_de_vente_calcule_et_saisie_validee()
    {
        var origine = new List<LigneFrais> { new() { Article = "402172", Designation = "Palette", Quantite = 2, PrixUnitaire = 10m } };
        List<LigneFrais>? validees = null;
        var f = FenetreFrais(origine, valider: l => { validees = l; return Task.FromResult<string?>(null); });

        Assert.Equal(10, f.Find("table.grille-frais tbody").QuerySelectorAll("tr").Length);   // 10 lignes, comme DEV100D9
        Changer(Ligne(f, 0).QuerySelectorAll("input[type=number]")[2], "15");
        Assert.Equal("23,00", Ligne(f, 0).QuerySelectorAll("td")[5].TextContent);   // 2 × 10 × 1,15
        Assert.Equal("23,00", f.Find("tfoot th.nombre").TextContent);

        Clic(Bouton(f, "Valider"));
        Assert.Equal(15m, validees![0].Marge);
        Assert.Equal(0m, origine[0].Marge);
    }

    [Fact]
    public void Frais_refus_de_la_page_garde_la_fenetre_ouverte()
    {
        var f = FenetreFrais([], valider: _ => Task.FromResult<string?>("Ligne 1 : quantité obligatoire"));

        Changer(Ligne(f, 0).QuerySelector("input.designation")!, "Transport express");
        Clic(Bouton(f, "Valider"));

        Assert.Equal("⚠ Ligne 1 : quantité obligatoire", f.Find("p.erreur").TextContent.Trim());
        Assert.False(Bouton(f, "Valider").HasAttribute("disabled"));
    }

    [Fact]
    public void Frais_recherche_d_article_a_partir_du_code_de_la_ligne()
    {
        var criteres = new List<CriteresArticleFrais>();
        var f = FenetreFrais([new LigneFrais { Article = "4021" }], c =>
        {
            criteres.Add(c);
            return Task.FromResult<List<ArticleFrais>>([new("402172", "Palette Europe", 8.5m), new("402180", "Palette perdue", 6m, Remplace: true)]);
        });

        Clic(Ligne(f, 0).QuerySelector("button.bouton-icone")!);

        Assert.Equal("4021", Assert.Single(criteres).Article);
        var trouves = f.FindAll(".liste-articles tbody tr");
        Assert.Equal(2, trouves.Count);
        Assert.Contains("ligne-soldee", trouves[1].ClassName);

        Clic(trouves[0]);
        Assert.Empty(f.FindAll("fieldset.recherche-articles"));
        Assert.Equal("402172", Ligne(f, 0).QuerySelector("input.article")!.GetAttribute("value"));
        Assert.Equal("Palette Europe", Ligne(f, 0).QuerySelector("input.designation")!.GetAttribute("value"));
    }

    [Fact]
    public void Frais_recherche_client_du_devis()
    {
        var criteres = new List<CriteresArticleFrais>();
        var f = FenetreFrais([], c => { criteres.Add(c); return Task.FromResult<List<ArticleFrais>>([]); });

        Clic(Ligne(f, 0).QuerySelector("button.bouton-icone")!);
        Assert.Contains("Aucun article trouvé.", f.Find("fieldset.recherche-articles").TextContent);
        Clic(Bouton(f, "Client du devis"));
        Soumettre(f.Find("form.criteres-article"));

        Assert.Equal((411100, 376), (criteres[1].CompteGeneral, criteres[1].CompteClient));
    }

    // Une recherche réussie après une recherche en erreur ne laisse pas l'ancien message affiché
    [Fact]
    public void Frais_erreur_de_recherche_effacee_par_la_recherche_suivante()
    {
        var essais = 0;
        var f = FenetreFrais([], _ => ++essais == 1
            ? Task.FromException<List<ArticleFrais>>(new InvalidOperationException("SQL0913"))
            : Task.FromResult<List<ArticleFrais>>([new("402172", "Palette Europe", 8.5m)]));

        Clic(Ligne(f, 0).QuerySelector("button.bouton-icone")!);
        Assert.Equal("⚠ Recherche des articles impossible : SQL0913", f.Find("fieldset.recherche-articles p.erreur").TextContent.Trim());

        Soumettre(f.Find("form.criteres-article"));
        Assert.Single(f.FindAll(".liste-articles tbody tr"));
        Assert.Empty(f.FindAll("p.erreur"));
    }

    // Recette du 13/11 : code saisi en majuscules, désignation de l'article reprise dès la saisie si la ligne n'en a pas
    [Fact]
    public void Frais_code_article_en_majuscules_et_designation_reprise()
    {
        var lus = new List<string>();
        var f = FenetreFrais([new LigneFrais(), new LigneFrais { Designation = "Ma désignation" }], designation: code =>
        {
            lus.Add(code);
            return Task.FromResult<string?>(code == "PAL01" ? "Palette Europe" : "Palette perdue");
        });

        Changer(Ligne(f, 0).QuerySelector("input.article")!, "pal01");
        Assert.Equal(["PAL01"], lus);
        Assert.Equal("PAL01", Ligne(f, 0).QuerySelector("input.article")!.GetAttribute("value"));
        Assert.Equal("Palette Europe", Ligne(f, 0).QuerySelector("input.designation")!.GetAttribute("value"));

        Changer(Ligne(f, 1).QuerySelector("input.article")!, "PAL010");
        Assert.Equal("Ma désignation", Ligne(f, 1).QuerySelector("input.designation")!.GetAttribute("value"));   // saisie gardée
        Assert.Empty(f.FindAll("p.erreur"));
    }

    // Code inconnu signalé sur sa ligne ; le message part quand la ligne est corrigée, pas quand une autre ligne change,
    // et ne remplace pas le message de la validation
    [Fact]
    public void Frais_code_article_inconnu_signale_sur_sa_ligne()
    {
        var f = FenetreFrais([], valider: _ => Task.FromResult<string?>("Ligne 3 : quantité obligatoire"),
            designation: code => Task.FromResult<string?>(code == "XYZ" ? null : "Palette"));

        Clic(Bouton(f, "Valider"));
        Changer(Ligne(f, 1).QuerySelector("input.article")!, "xyz");
        Assert.Equal("⚠ Ligne 2 : article XYZ inconnu.", f.Find("p.erreur-article").TextContent.Trim());
        Assert.Equal("", Ligne(f, 1).QuerySelector("input.designation")!.GetAttribute("value") ?? "");

        Changer(Ligne(f, 4).QuerySelector("input.article")!, "PAL01");
        Assert.Single(f.FindAll("p.erreur-article"));
        Assert.Contains(f.FindAll("p.erreur"), p => p.TextContent.Contains("Ligne 3 : quantité obligatoire"));

        Changer(Ligne(f, 1).QuerySelector("input.article")!, "PAL01");
        Assert.Empty(f.FindAll("p.erreur-article"));
    }

    // La recherche s'ouvre au-dessus de la grille des frais
    [Fact]
    public void Frais_recherche_au_dessus_de_la_grille()
    {
        var f = FenetreFrais([], _ => Task.FromResult<List<ArticleFrais>>([]));

        Clic(Ligne(f, 0).QuerySelector("button.bouton-icone")!);

        var corps = f.Find(".corps-fenetre").Children.Select(x => x.TagName.ToLowerInvariant()).ToList();
        Assert.True(corps.IndexOf("fieldset") < corps.IndexOf("table"));
    }

    // Recette du 13/11 : bandeau de la saisie d'un nouveau devis : mention « provisoire » ; sinon rien
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Bandeau_numero_provisoire(bool provisoire)
    {
        var entete = new EnteteComplement(new CleDevis(0, 0, 0, "C"), true, "411000 81052", "YQUEM", "C-ET ADH", "4 formats");
        var b = Render<BandeauComplement>(p => p.Add(x => x.Entete, entete).Add(x => x.Libelle, provisoire ? "Nouveau devis" : null)
            .Add(x => x.Provisoire, provisoire));

        Assert.Equal(provisoire, b.FindAll(".badge-provisoire").Count == 1);
        Assert.Contains("C-ET ADH", b.Markup);
    }

    // Recette du 18/11 (Dennis) : catégorie et sous-catégorie à droite du bandeau de la saisie ; absentes ailleurs
    [Fact]
    public void Bandeau_categorie_et_sous_categorie()
    {
        var entete = new EnteteComplement(new CleDevis(45977, 0, 1, "C"), true, "411000 13251", "MENADIER", "TEST DENNIS", "1 REF");
        var b = Render<BandeauComplement>(p => p.Add(x => x.Entete, entete)
            .Add(x => x.Categorie, "08 EMBALLAGES").Add(x => x.SousCategorie, "04 boîte droite"));

        Assert.Contains("avec-produit", b.Find(".bandeau-complement").ClassName);
        var produit = b.Find(".bandeau-produit").TextContent;
        Assert.Contains("08 EMBALLAGES", produit);
        Assert.Contains("04 boîte droite", produit);

        var sans = Render<BandeauComplement>(p => p.Add(x => x.Entete, entete));
        Assert.Empty(sans.FindAll(".bandeau-produit"));
    }

    // Le message de la validation reste quand on lance une recherche (deux messages distincts)
    [Fact]
    public void Frais_la_recherche_ne_cache_pas_l_erreur_de_validation()
    {
        var f = FenetreFrais([], _ => Task.FromResult<List<ArticleFrais>>([]), _ => Task.FromResult<string?>("Ligne 2 : article 999 inconnu"));

        Clic(Bouton(f, "Valider"));
        Clic(Ligne(f, 0).QuerySelector("button.bouton-icone")!);

        Assert.Contains(f.FindAll("p.erreur"), p => p.TextContent.Contains("Ligne 2 : article 999 inconnu"));
    }
}

using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Rubriques d'un élément (lot S3c-2), d'après SPTRUB, SPTABR / SPTARA, SPCIR et SPDFAB de DEV100.
//
// Tableau des rubriques (écran DEV10006, fichier AA000O) : type de tableau C (élément, section = machine de
// l'élément), P (pré-presse, 31) ou F (façonnage, 32) ; recherche SPTABR : catégorie + sous-catégorie + section, puis
// sans sous-catégorie, sans catégorie, puis sans section (catégorie + sous-catégorie, catégorie, rien) ; pour F,
// d'abord avec le chemin de façonnage du devis (DECHEF, TBCHEM). Case cochée (SPTARA) = rubrique déjà choisie.
//
// Contrôles du choix : 1649 (rubrique absente de E300F), 1711 (aucun lien C50001 : ni lié à la section de
// l'élément, ni non lié), 2501 / 2502 (format de tirage hors des bornes E300F TRLRMI…TRHAMX, éléments 1 à 30),
// contrôles inter-rubriques DEV075E (SPCIR1 à 3 : 557, 911).
// Questionnaire (DEV10007) des rubriques ajoutées : 25 (obligatoire), 26 / 27 (bornes), 780 / 783 (code matière),
// 73 (valeur hors des réponses prédéfinies E300B).
//
// Application (SPMODR / SPDFAB) : rubrique ajoutée = détail du lien (lié à la machine, sinon non lié) ; rubrique
// retirée = ses lignes supprimées. Gâche fixe (lot S3c-6, comme DEV100) : gâche d'une rubrique = LCGACH × coefficient
// (réponse LCOPT1, éléments identiques si frais fixes multipliés), par pose (LCEXPG 2) ou au mille (3) ;
// - aucune rubrique liée à la machine ajoutée ni retirée (IMPIMP à blanc) : gâche des ajoutées ajoutée, rien de retiré
//   pour les retirées (DEV100 ne soustrait pas dans ce cas) ;
// - une rubrique liée ajoutée ou retirée (*IN33 → IMPIMP 'R') : gâche remise à 0, − retirées (anciennes réponses),
//   + ajoutées, + rubriques liées gardées (RUM 'R'), + gâche de l'impression ; les rubriques non liées gardées ne sont
//   pas recomptées (comme DEV100) ; cadence recalculée ;
// - hypothèse (*IN26) : gâche inchangée ; gâche automatique : recalculée par le moteur.
// Cadence recalculée aussi si la rubrique porte une réduction de cadence.
// =====================================================================
public static class RubriquesDevis
{
    public const int TailleTableau = 68;

    // Recette du 18/11 (Dennis) : « (F4) » dans le libellé d'une question (E300F) renvoyait à la touche de liste de l'écran
    // 5250 ; sans objet sur le web (la liste est déroulante) : retiré à la lecture, espaces doublés ramenés à un seul.
    private static readonly System.Text.RegularExpressions.Regex ToucheF4 =
        new(@"\s*\(\s*F4[^)]*\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static string SansToucheF4(string libelle) =>
        libelle.Contains("F4", StringComparison.OrdinalIgnoreCase) ? ToucheF4.Replace(libelle, "") : libelle;

    // Type de tableau de l'élément : C (élément), P (pré-presse), F (façonnage)
    public static string TypeTableau(ElementDevis e) => e.Id switch { 31 => "P", 32 => "F", _ => "C" };

    private static string Section(ElementDevis e) => e.Id >= 31 ? "" : (e.machineImpression?.Id ?? "").Trim();

    private static string Z(string? v) => (v ?? "").Trim();

    // SPTABR : tableau AA000O le plus précis
    public static TableauRubrique? Tableau(Devis d, ElementDevis e, ReferentielDevis r)
    {
        var type = TypeTableau(e);
        var produit = Z(d.typeProduit?.Id);
        var cat = Z(d.Categorie?.Id);
        var scat = Z(d.souscategorie?.Id);
        var sect = type == "C" ? Section(e) : "";
        TableauRubrique? Un(string c, string sc, string se, string? chemin) =>
            r.TableauxRubriques.FirstOrDefault(t => Z(t.typeProduit) == produit && Z(t.typeTableau) == type && Z(t.catégorie) == c
                && Z(t.sousCategorie) == sc && Z(t.machine) == se && (chemin is null || Z(t.chemin) == chemin));
        if (type == "F" && Z(d.CheminFaconnage) is { Length: > 0 } chef)
        {
            var avecChemin = Un(cat, scat, sect, chef) ?? Un(cat, "", sect, chef) ?? Un("", "", sect, chef);
            if (avecChemin is not null) return avecChemin;
        }
        return Un(cat, scat, sect, null) ?? Un(cat, "", sect, null) ?? Un("", "", sect, null)
            ?? Un(cat, scat, "", null) ?? Un(cat, "", "", null) ?? Un("", "", "", null);
    }

    public static IEnumerable<RubriqueChoisie> Choisies(ElementDevis e) =>
        e.EtapesProcess.SelectMany(x => x.RubriquesChoisies).Where(x => x.rubrique is not null);

    private static Rubrique? Rubrique(ReferentielDevis r, int code)
    {
        var deux = r.Rubriques.Where(x => x.Id == code).Take(2).ToList();
        return deux.Count == 1 ? deux[0] : null;
    }

    // Revue du 17/11 : une ligne matière enregistrée (D60002) ne garde que son code matière, pas la réponse qui le donne
    // (« Rn » de la ligne modèle C50011) : sans ce lien, changer la réponse ne changeait plus la matière. Ligne modèle
    // retrouvée par la règle et la matière (= réponse enregistrée de la question).
    public static void RetrouverReponsesMatiere(RubriqueChoisie rubc)
    {
        if (rubc.lienMachineUtilise is not { } lien) return;
        var modeles = lien.LignesDetail.OfType<ModeleLigneRubriqueMatiere>().Where(x => x.ReponseMatiere is >= 1 and <= 5).ToList();
        foreach (var m in rubc.LignesFabrication.OfType<LigneFabricationMatiere>().Where(x => x.ReponseMatiere == 0 && x.matiere is not null))
        {
            var modele = modeles.FirstOrDefault(x => x.regle == m.regle && (int)rubc.Reponses[x.ReponseMatiere - 1] == m.matiere!.Id);
            if (modele is null) continue;
            m.ReponseMatiere = modele.ReponseMatiere;
            modeles.Remove(modele);
        }
    }

    // Cases du tableau (SPTARA) ; les rubriques choisies absentes du tableau sont ajoutées à la fin (HorsTableau)
    public static List<CaseRubrique> Cases(Devis d, ElementDevis e, ReferentielDevis r)
    {
        var choisies = Choisies(e).Select(x => x.rubrique.Id).ToHashSet();
        var cases = new List<CaseRubrique>();
        if (Tableau(d, e, r) is { } t)
            for (var i = 0; i < TailleTableau; i++)
                if (t.rubriques[i] != 0 && cases.All(c => c.Code != t.rubriques[i]))
                    cases.Add(new CaseRubrique(t.rubriques[i], Z(t.libelles[i]), choisies.Contains(t.rubriques[i]), t.dft[i], false,
                        Rubrique(r, t.rubriques[i])));
        foreach (var rubc in Choisies(e).Where(x => cases.All(c => c.Code != x.rubrique.Id)))
            cases.Add(new CaseRubrique(rubc.rubrique.Id, Z(rubc.rubrique.Nom), true, false, true, rubc.rubrique));
        return cases;
    }

    // Lien C50001 utilisable : lié à la section (machine) de l'élément, sinon non lié (KLRUB2 de SPTRUB)
    public static LienRubriqueMachine? Lien(Rubrique rub, ElementDevis e)
    {
        var section = Section(e);
        static LienRubriqueMachine? Seul(IEnumerable<LienRubriqueMachine> s)
        {
            var deux = s.Take(2).ToList();
            return deux.Count == 1 ? deux[0] : null;
        }
        return Seul(rub.LiensMachine.Where(x => x.LieMachine && section != "" && Z(x.machine?.Id) == section))
               ?? Seul(rub.LiensMachine.Where(x => !x.LieMachine));
    }

    // Contrôle du choix (boucle de SPTRUB sur DEV10006, puis SPCIR) : null si accepté, sinon le message
    public static string? ControlerChoix(Devis d, ElementDevis e, ReferentielDevis r, IReadOnlyCollection<int> choisies,
        IReadOnlyList<CaseRubrique> cases)
    {
        var dejaChoisies = Choisies(e).Select(x => x.rubrique.Id).ToHashSet();
        foreach (var code in choisies)
        {
            var rub = Rubrique(r, code);
            if (rub is null) return $"Rubrique {code} inexistante en table principale (1649)";
            if (dejaChoisies.Contains(code)) continue;   // rubrique gardée : son détail existe déjà
            if (Lien(rub, e) is null) return $"Rubrique {code} {Z(rub.Nom)} non liée à la machine {Section(e)} (1711)";
            if (e.Id < 31 && FormatTirage(rub, e.formatTirage?.Largeur ?? 0, e.formatTirage?.Hauteur ?? 0) is { } f)
                return $"Rubrique {code} {Z(rub.Nom)} : {f}";
        }
        return ControlerInterRubriques(d, e, r, choisies, cases.Select(c => c.Code).ToHashSet());
    }

    // Bornes du format de tirage de la rubrique (2501 / 2502), transcription littérale de SPTRUB
    public static string? FormatTirage(Rubrique rub, decimal largeur, decimal hauteur)
    {
        decimal lrmi = rub.LargeurMiniTirage, hami = rub.HauteurMiniTirage, lrmx = rub.LargeurMaxiTirage, hamx = rub.HauteurMaxiTirage;
        if (lrmi <= 0) return null;
        const string max = "format de tirage hors borne maximale (2501)";
        if (hauteur > lrmx && (hauteur > hamx || largeur > hamx)) return max;
        if (hauteur > hamx && (hauteur > lrmx || largeur > hamx)) return max;
        if ((largeur < lrmi && largeur < hami) || (hauteur < lrmi && hauteur < hami)
            || (largeur < lrmi && hauteur < lrmi) || (largeur < hami && hauteur < hami))
            return "format de tirage hors borne minimale (2502)";
        return null;
    }

    // SPCIR : contrôles inter-rubriques DEV075E du type de produit et du type de tableau
    public static string? ControlerInterRubriques(Devis d, ElementDevis e, ReferentielDevis r, IReadOnlyCollection<int> choisies,
        IReadOnlySet<int> tableau)
    {
        var produit = Z(d.typeProduit?.Id);
        var type = TypeTableau(e);
        var cat = Z(d.Categorie?.Id);
        var scat = Z(d.souscategorie?.Id);
        var sect = Section(e);
        foreach (var c in r.ControlesInterRubriques.Where(x => Z(x.TypeProduit) == produit && Z(x.TypeTableau) == type)
                     .OrderBy(x => x.Categorie).ThenBy(x => x.SousCategorie).ThenBy(x => x.Section).ThenBy(x => x.Ligne))
        {
            if (Z(c.Categorie) != "" && Z(c.Categorie) != cat) continue;
            if (Z(c.SousCategorie) != "" && Z(c.SousCategorie) != scat) continue;
            if (Z(c.Section) != "" && Z(c.Section) != sect) continue;
            if (EvaluerControle(c, choisies, tableau) is { } erreur) return erreur;
        }
        return null;
    }

    public static string? EvaluerControle(ControleInterRubriques c, IReadOnlyCollection<int> choisies, IReadOnlySet<int> tableau)
    {
        var l1 = c.Liste1.Where(x => x != 0).ToList();
        var l2 = c.Liste2.Where(x => x != 0).ToList();
        var obs = Z(c.Observation) is { Length: > 0 } o ? $" : {o}" : "";
        switch (Z(c.TypeControle))
        {
            case "1":   // une rubrique de la liste 1 présente dans le tableau doit être choisie
                if (l1.Any(tableau.Contains) && !l1.Any(choisies.Contains))
                    return $"Contrôle inter-rubriques : une des rubriques {string.Join(", ", l1.Where(tableau.Contains))} doit être choisie{obs} (557)";
                break;
            case "2":   // une rubrique de la liste 1 choisie impose une rubrique de la liste 2
                if (l1.Any(choisies.Contains) && l2.Any(tableau.Contains) && !l2.Any(choisies.Contains))
                    return $"Contrôle inter-rubriques : avec la rubrique {l1.First(choisies.Contains)}, une des rubriques {string.Join(", ", l2.Where(tableau.Contains))} doit être choisie{obs} (911)";
                break;
            case "3":   // rubriques incompatibles : liste 1 et liste 2
                if (l1.Any(choisies.Contains) && l2.Any(choisies.Contains))
                    return $"Contrôle inter-rubriques : rubriques {l1.First(choisies.Contains)} et {l2.First(choisies.Contains)} incompatibles{obs} (911)";
                break;
        }
        return null;
    }

    public static QuestionDefinition?[] Questions(Rubrique rub) =>
        [rub.Question1, rub.Question2, rub.Question3, rub.Question4, rub.Question5];

    // Réponses par défaut (TRRVD1 à 5) des questions d'une rubrique
    public static decimal[] ReponsesParDefaut(Rubrique rub) =>
        Questions(rub).Select(q => q is null || Z(q.Libelle) == "" ? 0 : q.ReponseParDefaut).ToArray();

    // Contrôle d'une réponse (questionnaire DEV10007) : null si acceptée, sinon le message
    public static string? ControlerReponse(QuestionDefinition? q, decimal valeur, Func<int, Matiere?> matiere)
    {
        if (q is null || Z(q.Libelle) == "") return null;
        var crd = Z(q.codeRecherche);
        if (valeur != 0)
        {
            if (valeur < q.BorneMini) return $"{Z(q.Libelle)} : réponse inférieure à la borne minimale {q.BorneMini:0.##} (26)";
            if (valeur > q.BorneMaxi) return $"{Z(q.Libelle)} : réponse supérieure à la borne maximale {q.BorneMaxi:0.##} (27)";
            if (crd != "")
            {
                if (valeur != decimal.Truncate(valeur) || matiere((int)valeur) is not { } m)
                    return $"{Z(q.Libelle)} : code de matière {valeur:0.##} inexistant (783)";
                if (Z(m.CodeRecherche) != crd) return $"{Z(q.Libelle)} : code de matière {valeur:0} du mauvais type (780)";
            }
        }
        else if (q.reponseObligatoire) return $"{Z(q.Libelle)} : réponse obligatoire (25)";
        if (crd == "" && q.ValeursPossibles.Count > 0 && q.ValeursPossibles.All(v => v.Valeur != valeur))
            return $"{Z(q.Libelle)} : valeur {valeur:0.##} non autorisée pour cette rubrique (73)";
        return null;
    }

    // Application du choix (contrôlé) : rubriques retirées, rubriques ajoutées avec leurs réponses, gâche, cadence
    public static void Appliquer(ElementDevis e, ReferentielDevis r, decimal perteBobine, IReadOnlyCollection<int> choisies,
        IReadOnlyList<RubriqueAjoutee> ajoutees, bool hypothese = false)
    {
        var gacheAuto = e.devis?.typeProduit?.CalculGacheAutomatique == true;
        var cadence = false;
        var liee = false;                                   // *IN33 : rubrique liée à la machine ajoutée ou retirée
        var retirees = new List<decimal>();                 // gâche des rubriques retirées (RUM 'S')
        var ajouteesGache = new List<RubriqueChoisie>();    // rubriques ajoutées (RUM 'A')

        // Rubriques retirées (RUM 'S') : lignes supprimées, gâche fixe de la rubrique retirée (anciennes réponses)
        foreach (var etape in e.EtapesProcess.ToList())
        {
            foreach (var rubc in etape.RubriquesChoisies.Where(x => x.rubrique is not null && !choisies.Contains(x.rubrique.Id)).ToList())
            {
                if (rubc.lienMachineUtilise is { } ancien) retirees.Add(GacheRubrique(e, ancien, rubc.Reponses));
                liee |= rubc.LieMachine;
                cadence |= rubc.ReductionCadence != 0;
                etape.RubriquesChoisies.Remove(rubc);
            }
            if (etape.RubriquesChoisies.Count == 0) e.EtapesProcess.Remove(etape);
        }

        // Rubriques ajoutées (RUM 'A') : une étape par rubrique (opération process de la rubrique), détail du lien
        var presentes = Choisies(e).Select(x => x.rubrique.Id).ToHashSet();
        var ordre = e.EtapesProcess.Count == 0 ? 0 : e.EtapesProcess.Max(x => x.Ordre);
        foreach (var a in ajoutees)
        {
            if (presentes.Contains(a.Code) || Rubrique(r, a.Code) is not { } rub || Lien(rub, e) is not { } lien) continue;
            ordre += 10;
            var etape = new EtapeProcess(e) { Ordre = ordre, Etape = Z(rub.OperationProcess) is { Length: > 0 } op ? op : "9999" };
            var rubc = new RubriqueChoisie(etape)
            {
                rubrique = rub,
                lienMachineUtilise = lien,
                LieMachine = lien.LieMachine,
                ReductionCadence = lien.ReductionCadence,
                typeReductionCadence = lien.TypeReductionCadence,
                SequenceGache = lien.SequenceGache,
                TauxGacheVariable = lien.GacheVariableEtape,
                AValoriser = true,
            };
            Array.Copy(a.Reponses, rubc.Reponses, Math.Min(5, a.Reponses.Length));
            foreach (var modele in lien.LignesDetail)
                if (LigneFabricationFactory.CreateLigneFabrication(e, modele) is { } l) rubc.LignesFabrication.Add(l);
            etape.RubriquesChoisies.Add(rubc);
            e.EtapesProcess.Add(etape);
            presentes.Add(a.Code);
            ajouteesGache.Add(rubc);
            liee |= lien.LieMachine;
            cadence |= rubc.ReductionCadence != 0;
        }

        if (!gacheAuto && !hypothese)
        {
            var impression = liee && !e.SansImpression ? PapierMachineDevis.GacheImpression(e, e.rubriqueImpression, perteBobine, r.RetirationDeduiteDeLaGache) : 0;
            e.ToursGacheFixe = GacheApresChoix(e, retirees, ajouteesGache, liee, impression);
        }
        if (liee) cadence = true;

        if (cadence && e.LignesImpression.Count > 0) e.CadenceARecalculer = true;
        new MoteurDevis(r, perteBobine).TraiteElement(e);
    }

    // Gâche fixe après ajout / retrait de rubriques (SPMODR / SPDFAB, lot S3c-6, voir l'en-tête) : retirees = gâches des
    // rubriques retirées (anciennes réponses) ; ajoutees = rubriques ajoutées (déjà dans l'élément) ; liee = *IN33 ;
    // gacheImpression = MULGACFIX (comptée seulement si liee). Additions tronquées une à une, comme E4NTRG.
    public static int GacheApresChoix(ElementDevis e, IReadOnlyList<decimal> retirees, IReadOnlyList<RubriqueChoisie> ajoutees,
        bool liee, decimal gacheImpression)
    {
        decimal total = liee ? 0 : e.ToursGacheFixe;
        if (liee)
            foreach (var g in retirees) total = decimal.Truncate(total - g);
        foreach (var rubc in ajoutees)
            if (rubc.lienMachineUtilise is { } l) total = decimal.Truncate(total + GacheRubrique(e, l, rubc.Reponses));
        if (liee)
        {
            foreach (var rubc in Choisies(e).Where(x => x.LieMachine && !ajoutees.Contains(x)))
                if (rubc.lienMachineUtilise is { } l) total = decimal.Truncate(total + GacheRubrique(e, l, rubc.Reponses));
            total += gacheImpression;
        }
        return (int)Math.Max(0, total);
    }

    // Gâche fixe de l'élément après ajout (sens 1) ou retrait (sens -1) de la gâche d'une rubrique (SPDFAB)
    public static int Gache(ElementDevis e, LienRubriqueMachine? lien, decimal[] reponses, int sens)
    {
        if (lien is null) return e.ToursGacheFixe;
        return (int)Math.Max(0, decimal.Truncate(e.ToursGacheFixe + sens * GacheRubrique(e, lien, reponses)));
    }

    // Gâche fixe d'une rubrique (WLCGACH de SPDFAB), en tours, avant troncature
    public static decimal GacheRubrique(ElementDevis e, LienRubriqueMachine lien, decimal[] reponses)
    {
        var option = Z(lien.ReponseMultiplieLaGacheFixe);
        decimal gache = lien.GacheFixeEtape;
        if (Z(e.FraisFixesMultiplies) == "O" && option == "") gache *= Math.Max(1, e.ElementsIdentiques);
        decimal coefficient = option is "1" or "2" or "3" or "4" or "5" ? reponses[option[0] - '1'] : 1;
        var w = coefficient * gache;
        var hauteurTirage = e.formatTirage?.Hauteur ?? 0;
        switch (Z(lien.ExpressionGacheFixe))
        {
            case "2" when e.Poses > 0: w /= e.Poses; break;
            case "3" when hauteurTirage > 0: w = w * 1000 / hauteurTirage; break;
        }
        return decimal.Round(w, 4, MidpointRounding.ToZero);
    }
}

// Case du tableau des rubriques (DEV10006) : HorsTableau = rubrique choisie absente du tableau AA000O
public sealed record CaseRubrique(int Code, string Libelle, bool Choisie, bool ParDefaut, bool HorsTableau, Rubrique? Rubrique);

// Rubrique ajoutée et ses réponses (questionnaire DEV10007)
public sealed record RubriqueAjoutee(int Code, decimal[] Reponses);

// Nouvelles réponses d'une rubrique déjà choisie (questionnaire de la fenêtre des rubriques, revue du 17/11)
public sealed record ReponsesRubrique(RubriqueChoisie Rubrique, decimal[] Reponses);

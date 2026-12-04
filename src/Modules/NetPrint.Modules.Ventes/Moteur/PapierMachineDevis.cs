using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Papier et machine d'impression d'un élément (lot S3c-1), d'après l'écran 4 de DEV100.
//
// Papier :
//   - fichier papier B7000F (clé RSOC + RPAPIE) ; recherche par sorte / sous-sorte comme la fenêtre B7000FR ;
//   - SPCTR4 : papier codé = la fiche fournit sorte, sous-sorte, blanc / couleur / carbone, feuille / bobine, grammage,
//     coloris, laize et hauteur (format papier DDLRFP / DDHAFP) et l'épaisseur ; papier non codé (999999) : zones
//     saisies, contrôles 990 (sorte), 1424 (sous-sorte), 36 (grammage), 1184 (feuille / bobine) ;
//   - SPRPAP : papier changé = prix remis à zéro puis repris de la fiche (fournisseur 1, unité, date et prix d'achat 1,
//     conditionnement, commentaire, papier stocké FSSTOK) ; papier fourni par le client (provenance C) ou élément sans
//     papier (sorte « * ») : prix à zéro. Le prix reste modifiable ensuite.
// Machine (SPMACH, SPMODR, SPDFAB) :
//   - machine de tirage existante (C800F RSMCHT = 'O', AA000J) : sinon 1678 ;
//   - rubrique d'impression C50002 de la machine pour les couleurs recto / verso / basculées, sinon le cas général
//     « ** » : sinon 9010 ;
//   - reconstitution (IMPIMP = 'C') : lignes d'impression recréées depuis C50021, rubriques liées à la machine
//     recréées depuis leur détail pour la nouvelle machine, cadence des lignes de roulage recalculée ;
//   - gâche fixe de l'impression (MULGACFIX) : LIGACH + LIGACG × groupes (NPQ, × éléments identiques si les frais
//     fixes sont multipliés, retiration en feuille déduite), divisés par les poses (LIEXPG = 2) ou ramenés au mille
//     (LIEXPG = 3) ; ici on retire la gâche de l'ancienne rubrique d'impression et on ajoute celle de la nouvelle,
//     la gâche des autres rubriques est gardée.
// Lot S3c-4 : cadence par CALCAD (ImpressionDevis), contrôle des formats de la machine (SPMACH 420, 421, 41, 44),
// élément sans impression (machine « *** »), reconstitution de l'impression au changement de couleurs (IMPIMP = 'C').
// Lot S3c-5 : au changement de couleurs, rubriques liées à la machine ou portant une gâche fixe recréées depuis leur
// détail (RUM 'U') ; gâche fixe reconstituée à chaque reconstitution ou recalcul (IMPIMP 'C' / 'R' : E4NTRG remis à
// zéro puis somme des gâches des rubriques et de l'impression), puis proportionnelle aux éléments identiques si les
// frais fixes ne sont pas multipliés (CDET10) ; rubrique « > » si plusieurs passages (CALPAS).
// =====================================================================

// Fiche papier B7000F (fournisseur 1)
public sealed record PapierCatalogue(
    int Code, string Sorte, string SousSorte, string Bck, string FeuilleOuBobine, int Grammage, string Coloris,
    int Laize, int Hauteur, int Fournisseur, string UniteAchat, int DateAchat, decimal PrixAchat, string Conditionnement,
    int ConditionnementNumerique, string Commentaire, string Stocke, int Epaisseur, string UniteEpaisseur, string Utilisable)
{
    public string Format => Hauteur > 0 ? $"{Laize} × {Hauteur}" : $"laize {Laize}";
}

// Zones papier d'un élément (D60001) : valeurs d'origine et écriture
public sealed record EtatPapier(
    string Sorte, string SousSorte, string Bck, string FeuilleOuBobine, int Grammage, string Coloris, int CodePapier,
    decimal Laize, decimal Hauteur, decimal Epaisseur, string UniteEpaisseur, int Fournisseur, string UniteAchat, int DateAchat,
    decimal PrixAchat, string Conditionnement, int ConditionnementNumerique, string Commentaire, string Stocke)
{
    public const int NonCode = 999999;

    public static EtatPapier De(ElementDevis e) => new(
        (e.Sorte ?? "").Trim(), (e.SousSorte ?? "").Trim(), (e.BlancCoulCarbone ?? "").Trim(), (e.FeuilleOuBobine ?? "").Trim(),
        e.support?.grammage ?? 0, (e.support?.coloris ?? "").Trim(), e.CodePapier,
        e.support?.Format?.Largeur ?? 0, e.support?.Format?.Hauteur ?? 0,
        e.support?.epaisseur?.Longueur ?? 0, (e.support?.epaisseur?.Unite ?? "").Trim(),
        e.Fournisseur, (e.support?.UniteAchat ?? "").Trim(), e.DateAchat, e.support?.PrixAchat ?? 0,
        (e.Conditionnement ?? "").Trim(), e.support?.ConditionnePar ?? 0, (e.Commentaire ?? "").Trim(), (e.PapierStocke ?? "").Trim());

    public bool SansPapier => Sorte == "*";

    // Même papier (hors prix) : un changement de papier remet le prix à zéro (SPRPAP)
    public bool MemePapier(EtatPapier autre) =>
        Sorte == autre.Sorte && SousSorte == autre.SousSorte && Grammage == autre.Grammage && Coloris == autre.Coloris
        && CodePapier == autre.CodePapier && Laize == autre.Laize && Hauteur == autre.Hauteur;

    public void Appliquer(ElementDevis e, ReferentielDevis r)
    {
        e.Sorte = Sorte;
        e.SousSorte = SousSorte;
        e.SansPapier = SansPapier;
        e.support ??= new SupportDevis();
        e.support.sousSorte = SansPapier || Sorte == "" ? null : r.GetSousSorte(Sorte, SousSorte);
        e.BlancCoulCarbone = Bck;
        e.FeuilleOuBobine = FeuilleOuBobine;
        e.support.grammage = Grammage;
        e.Grammage = Grammage;
        e.support.coloris = Coloris;
        e.Coloris = Coloris;
        e.CodePapier = CodePapier;
        e.support.NonCode = CodePapier == NonCode;
        e.support.Format = new FormatBase(Laize, Hauteur, FormatBase.UNITEMM);
        e.FormatPapier = new FormatBase(Laize, Hauteur, FormatBase.UNITEMM);
        e.support.epaisseur = new Epaisseur { Longueur = Epaisseur, Unite = UniteEpaisseur };
        e.Epaisseur = (int)Epaisseur;
        e.Fournisseur = Fournisseur;
        e.support.UniteAchat = UniteAchat;
        e.UniteAchat = UniteAchat;
        e.DateAchat = DateAchat;
        e.support.PrixAchat = PrixAchat;
        e.PrixAchat = PrixAchat;
        e.Conditionnement = Conditionnement;
        e.support.ConditionnePar = ConditionnementNumerique;
        e.Commentaire = Commentaire;
        e.PapierStocke = Stocke;
    }

    // Prix à zéro (SPRPAP : papier changé, fourni par le client ou élément sans papier)
    public EtatPapier SansPrix() => this with
    {
        Fournisseur = 0, UniteAchat = "", DateAchat = 0, PrixAchat = 0, Conditionnement = "", ConditionnementNumerique = 0,
        Commentaire = "", Stocke = "",
    };
}

public static class PapierMachineDevis
{
    // Lot S5b : prix du papier « du jour » (SPRPAP avec TFP à '0' : copie, renouvellement, réactualisation). Papier codé
    // (≠ 999999), ni « sans papier » ni fourni par le client : prix remis à zéro puis relus dans la fiche papier
    // (fournisseur 1) ; fiche absente : prix nuls, non stocké (E4HSTK = 'N'). Les autres papiers sont inchangés.
    public static EtatPapier PrixDuJour(EtatPapier actuel, PapierCatalogue? fiche, string provenance)
    {
        if (actuel.SansPapier || actuel.CodePapier == EtatPapier.NonCode || provenance.Trim() == "C") return actuel;
        if (fiche is null) return actuel.SansPrix() with { Stocke = "N" };
        return actuel.SansPrix() with
        {
            Fournisseur = fiche.Fournisseur, UniteAchat = fiche.UniteAchat.Trim(), DateAchat = fiche.DateAchat, PrixAchat = fiche.PrixAchat,
            Conditionnement = fiche.Conditionnement.Trim(), ConditionnementNumerique = fiche.ConditionnementNumerique,
            Commentaire = fiche.Commentaire.Trim(), Stocke = fiche.Stocke.Trim(),
        };
    }

    // Papier codé choisi dans le fichier papier (SPCTR4 puis SPRPAP)
    public static EtatPapier PapierCode(EtatPapier actuel, PapierCatalogue p, string provenance)
    {
        var nouveau = actuel with
        {
            Sorte = p.Sorte.Trim(), SousSorte = p.SousSorte.Trim(), Bck = p.Bck.Trim(), FeuilleOuBobine = p.FeuilleOuBobine.Trim(),
            Grammage = p.Grammage, Coloris = p.Coloris.Trim(), CodePapier = p.Code, Laize = p.Laize, Hauteur = p.Hauteur,
            Epaisseur = p.Epaisseur, UniteEpaisseur = p.UniteEpaisseur.Trim(),
        };
        if (provenance.Trim() == "C") return nouveau.SansPrix();
        return nouveau.SansPrix() with
        {
            Fournisseur = p.Fournisseur, UniteAchat = p.UniteAchat.Trim(), DateAchat = p.DateAchat, PrixAchat = p.PrixAchat,
            Conditionnement = p.Conditionnement.Trim(), ConditionnementNumerique = p.ConditionnementNumerique,
            Commentaire = p.Commentaire.Trim(), Stocke = p.Stocke.Trim(),
        };
    }

    // Papier non codé (999999) : zones saisies, contrôlées comme SPCTR4 ; null + message si refusé
    public static (EtatPapier? Papier, string? Erreur) PapierNonCode(EtatPapier actuel, ReferentielDevis r, string sorte, string sousSorte,
        int grammage, string coloris, decimal laize, decimal hauteur, decimal prix, string unite, string provenance,
        decimal epaisseur = 0, string uniteEpaisseur = "")
    {
        sorte = sorte.Trim().ToUpperInvariant();
        sousSorte = sousSorte.Trim().ToUpperInvariant();
        if (r.SousSortes.All(x => x.sorte.code != sorte)) return (null, $"Sorte de papier {sorte} inexistante (990)");
        if (r.GetSousSorte(sorte, sousSorte) is null) return (null, $"Sous-sorte {sorte} / {sousSorte} inexistante (1424)");
        if (grammage <= 0) return (null, "Grammage obligatoire (36)");
        if (grammage > 9999) return (null, "Grammage trop grand (4 chiffres, DDGRAM)");
        // Lot S3c-7 : laize nulle = papier à rechercher par l'imposition (code 0, feuille ; SPRCPA)
        var aRechercher = laize <= 0;
        var nouveau = actuel.SansPrix() with
        {
            Sorte = sorte, SousSorte = sousSorte, Grammage = grammage, Coloris = coloris.Trim().ToUpperInvariant(),
            Bck = coloris.Trim() == "" ? "B" : "C", FeuilleOuBobine = aRechercher || hauteur > 0 ? "F" : "B",
            CodePapier = aRechercher ? 0 : EtatPapier.NonCode, Laize = aRechercher ? 0 : laize, Hauteur = aRechercher ? 0 : hauteur,
            // Recette du 25/11 (Dennis) : épaisseur saisie avec le papier non codé (DDEPAIS, DDUNEPAI)
            Epaisseur = Math.Max(0, epaisseur), UniteEpaisseur = uniteEpaisseur.Trim(),
        };
        if (provenance.Trim() != "C") nouveau = nouveau with { PrixAchat = prix, UniteAchat = unite.Trim().ToUpperInvariant() };
        return (nouveau, null);
    }

    // Élément sans papier : sorte « * », grammage et format gardés (SPCTR4 les exige), prix à zéro
    public static EtatPapier SansPapier(EtatPapier actuel) =>
        actuel.SansPrix() with { Sorte = "*", SousSorte = "", CodePapier = 0, Coloris = "", Bck = "" };

    // Contrôle du changement de machine : null si possible, sinon le message (rien n'est modifié)
    public const string SansImpression = "***";

    public static string? ControlerMachine(ElementDevis e, ReferentielDevis r, string code, out MachineImpression? machine,
        out RubriqueImpression? rubrique, out Dictionary<RubriqueChoisie, LienRubriqueMachine> liens)
    {
        liens = [];
        rubrique = null;
        machine = null;
        // Lot S3c-4 : élément sans impression : les rubriques liées prennent leur détail non lié à une machine
        if (code == SansImpression)
        {
            foreach (var rubc in RubriquesAReconstituer(e))
            {
                var lienNonLie = Seul(rubc.rubrique.LiensMachine.Where(x => !x.LieMachine));
                if (lienNonLie is null && !rubc.LieMachine) continue;   // recette du 04/12 : rubrique non liée gardée
                if (lienNonLie is null) return $"La rubrique {rubc.rubrique.Id} {rubc.rubrique.Nom?.Trim()} n'a pas de détail sans machine d'impression";
                liens[rubc] = lienNonLie;
            }
            return null;
        }
        machine = r.MachinesImpression.FirstOrDefault(x => x.Id == code);
        if (machine is null) return $"Machine {code} inexistante ou n'est pas une machine de tirage (1678)";
        rubrique = ImpressionDevis.RubriqueImpression(r, e, machine);
        if (rubrique is null)
            return $"Aucune rubrique d'impression pour la machine {code} en {e.CouleursRecto} / {e.CouleursVerso} / {e.CouleursBascule} couleurs (9010)";
        if (ImpressionDevis.ControlerFormats(e, machine) is { } erreurFormat) return erreurFormat;
        foreach (var rubc in RubriquesAReconstituer(e))
        {
            var m = machine;
            var lien = Seul(rubc.rubrique.LiensMachine.Where(x => x.LieMachine && x.machine == m))
                       ?? Seul(rubc.rubrique.LiensMachine.Where(x => !x.LieMachine));
            if (lien is null && !rubc.LieMachine) continue;   // recette du 04/12 : rubrique non liée sans détail pour la machine : gardée
            if (lien is null) return $"La rubrique {rubc.rubrique.Id} {rubc.rubrique.Nom?.Trim()} n'a pas de détail pour la machine {code}";
            liens[rubc] = lien;
        }
        return null;
    }

    // Rubriques dont le détail suit la machine d'impression : celles dont le lien en cours est lié à la machine, et aussi
    // celles qui ont un lien lié à une machine dans C50001 (KLRUB2 de SPTRUB : lien de la section, sinon non lié).
    // Recette du 04/12 (Dennis, LIS33 devis 90125/0/1, élément A1 copié de A puis passé de la HP6000 à l'ECUT) : la ligne
    // 132100 HP6000 Réglage d'une rubrique restait, alors que DEV100 la remplace par la ligne de l'ECUT. La rubrique n'était
    // pas reconstituée : seules les rubriques dont le lien en cours est lié (LieMachine) l'étaient. Cause probable, à
    // confirmer sur la base : lien lié de la HP6000 non retrouvé (Seul) au chargement, d'où le lien non lié en cours.
    // Une rubrique non liée sans détail pour la nouvelle machine est gardée telle quelle (pas de refus, comme avant).
    private static IEnumerable<RubriqueChoisie> RubriquesAReconstituer(ElementDevis e) =>
        e.EtapesProcess.SelectMany(x => x.RubriquesChoisies)
            .Where(x => x.rubrique is not null && (x.LieMachine || x.rubrique.LiensMachine.Any(l => l.LieMachine)));

    // Gâche fixe de la rubrique d'impression (MULGACFIX de DEV100), en tours
    // retirationDeduite : PGMETHG = '2' (ReferentielDevis.RetirationDeduiteDeLaGache)
    public static int GacheImpression(ElementDevis e, RubriqueImpression? ri, decimal perteBobine, bool retirationDeduite = true)
    {
        if (ri is null) return 0;
        decimal groupes;
        try { groupes = Precalculs.Calculer("NPQ", e, null, perteBobine) ?? 0; }
        catch (Exception) { groupes = 0; }
        if ((e.FeuilleOuBobine ?? "").Trim() == "F" && e.CouleursBascule == 0 && retirationDeduite && (e.VersoIdentique ?? "").Trim() != "O")
            groupes -= Math.Min(e.CouleursRecto, e.CouleursVerso);
        decimal g = ri.GacheFixeParGroupe * ((e.FraisFixesMultiplies ?? "").Trim() == "O" ? Math.Max(1, e.ElementsIdentiques) : 1);
        g = Math.Truncate(g * groupes);
        decimal h = ri.GacheFixeInitiale;
        var hauteurTirage = e.formatTirage?.Hauteur ?? 0;
        switch ((ri.ExpressionGacheFixe ?? "").Trim())
        {
            case "2" when e.Poses > 0:
                g = Math.Truncate(g / e.Poses);
                h = Math.Truncate(h / e.Poses);
                break;
            case "3" when hauteurTirage > 0:
                g = Math.Truncate(g * 1000 / hauteurTirage);
                h = Math.Truncate(h * 1000 / hauteurTirage);
                break;
        }
        return (int)Math.Max(0, g + h);
    }

    // Reconstitution de l'impression après le changement de machine (contrôlé par ControlerMachine)
    // machine null : élément sans impression (lot S3c-4)
    public static void ChangerMachine(ElementDevis e, ReferentielDevis r, decimal perteBobine, MachineImpression? machine,
        Dictionary<RubriqueChoisie, LienRubriqueMachine> liens, bool hypothese = false)
    {
        if (machine is null)
        {
            e.SansImpression = true;          // machine retirée
            e.rubriqueImpression = null;
        }
        else
        {
            e.SansImpression = false;
            e.machineImpression = machine;    // marque l'impression à reconstituer et la cadence à recalculer
        }
        // Rubriques liées : détail de la nouvelle machine (lien lié, sinon lien non lié, comme au chargement)
        foreach (var (rubc, lien) in liens) RecreerDetail(e, rubc, lien);
        e.ImpressionAConstituer = true;
        e.CadenceARecalculer = true;
        new MoteurDevis(r, perteBobine).TraiteElement(e);
        ReconstituerGacheFixe(e, perteBobine, e.ElementsIdentiques, rubriques: true, hypothese, r.RetirationDeduiteDeLaGache);
    }

    // Détail d'une rubrique recréé depuis son lien C50001 (réponses gardées)
    private static void RecreerDetail(ElementDevis e, RubriqueChoisie rubc, LienRubriqueMachine lien)
    {
        rubc.DetailAConstituer = false;
        rubc.lienMachineUtilise = lien;
        rubc.LieMachine = lien.LieMachine;
        rubc.ReductionCadence = lien.ReductionCadence;
        rubc.typeReductionCadence = lien.TypeReductionCadence;
        rubc.LignesFabrication.Clear();
        foreach (var modele in lien.LignesDetail)
            if (LigneFabricationFactory.CreateLigneFabrication(e, modele) is { } l) rubc.LignesFabrication.Add(l);
        rubc.AValoriser = true;
    }

    // Gâche fixe reconstituée (SPDFAB, IMPIMP 'C' ou 'R') : E4NTRG remis à 0, puis gâche des rubriques choisies
    // (LCGACH × coefficient, ajoutée et tronquée rubrique par rubrique) si rubriques = true, et gâche de l'impression
    // (MULGACFIX) ; puis, si les frais fixes ne sont pas multipliés, × éléments identiques / ancien nombre (CDET10).
    // Lot S3c-6, comme DEV100 :
    // - changement de couleurs sans changement de machine (rubriques = false) : les rubriques sont en RUM 'U' (gâche
    //   retirée puis rajoutée après la remise à 0, bilan nul) : seule la gâche de l'impression reste ;
    // - hypothèse (option HY, *IN26 : nouvelle hypothèse, hypothèses automatiques) : gâche ni remise à 0 ni ajoutée,
    //   seul CDET10 s'applique.
    // Gâche automatique : inchangée (calculée par le moteur).
    public static void ReconstituerGacheFixe(ElementDevis e, decimal perteBobine, int identiquesAvant, bool rubriques = true,
        bool hypothese = false, bool retirationDeduite = true)
    {
        if (e.devis?.typeProduit?.CalculGacheAutomatique == true) return;
        decimal total = e.ToursGacheFixe;
        if (!hypothese)
        {
            total = 0;
            if (rubriques)
                foreach (var rubc in e.EtapesProcess.SelectMany(x => x.RubriquesChoisies))
                    if (rubc.lienMachineUtilise is { } lien)
                        total = decimal.Truncate(total + RubriquesDevis.GacheRubrique(e, lien, rubc.Reponses));
            if (!e.SansImpression) total += GacheImpression(e, e.rubriqueImpression, perteBobine, retirationDeduite);
        }
        e.ToursGacheFixe = (int)Math.Max(0, ElementsIdentiquesGache(e, total, identiquesAvant));
    }

    // CDET10 : gâche fixe × éléments identiques / ancien nombre si les frais fixes ne sont pas multipliés
    public static decimal ElementsIdentiquesGache(ElementDevis e, decimal gache, int identiquesAvant)
    {
        if ((e.FraisFixesMultiplies ?? "").Trim() == "O" || identiquesAvant == 0 || identiquesAvant == e.ElementsIdentiques) return gache;
        return decimal.Truncate(gache * e.ElementsIdentiques / identiquesAvant);
    }

    // ---------- Changement de couleurs (lot S3c-4, IMPIMP = 'C' de SPMODR) ----------
    // null si les nouvelles couleurs sont possibles sur la machine, sinon le message (9010, 44)
    public static string? ControlerCouleurs(ElementDevis e, ReferentielDevis r)
    {
        if (e.SansImpression || e.machineImpression is null) return null;
        if (ImpressionDevis.RubriqueImpression(r, e, e.machineImpression) is null)
            return $"Aucune rubrique d'impression pour la machine {e.machineImpression.Id.Trim()} en {e.CouleursRecto} / {e.CouleursVerso} / {e.CouleursBascule} couleurs (9010)";
        return ImpressionDevis.ControlerFormats(e, e.machineImpression);
    }

    // Lignes d'impression recréées depuis C50021 pour les nouvelles couleurs, cadence recalculée. Lot S3c-5 (RUM 'U') :
    // rubriques liées à la machine, ou non liées portant une gâche fixe, recréées depuis leur détail (réponses gardées) ;
    // lot S3c-6 : gâche fixe = gâche de l'impression seule (bilan nul des rubriques 'U', comme DEV100), inchangée en
    // hypothèse. couleursAvant : gardé pour l'appelant (couleurs du dernier calcul).
    public static void ReconstituerCouleurs(ElementDevis e, ReferentielDevis r, decimal perteBobine, int[] couleursAvant,
        bool hypothese = false)
    {
        foreach (var rubc in e.EtapesProcess.SelectMany(x => x.RubriquesChoisies).ToList())
        {
            if (rubc.rubrique is null || rubc.lienMachineUtilise is not { } actuel) continue;
            if (!actuel.LieMachine && !rubc.LieMachine && actuel.GacheFixeEtape <= 0) continue;
            RecreerDetail(e, rubc, RubriquesDevis.Lien(rubc.rubrique, e) ?? actuel);
        }
        e.ImpressionAConstituer = true;
        e.CadenceARecalculer = true;
        new MoteurDevis(r, perteBobine).TraiteElement(e);
        ReconstituerGacheFixe(e, perteBobine, e.ElementsIdentiques, rubriques: false, hypothese, r.RetirationDeduiteDeLaGache);
    }

    private static T? Seul<T>(IEnumerable<T> source) where T : class
    {
        var deux = source.Take(2).ToList();
        return deux.Count == 1 ? deux[0] : null;
    }
}

// Choix fait dans la fenêtre du papier (lot S3c-1) : papier codé, papier non codé saisi, ou élément sans papier
public sealed record PapierNonCodeSaisi(string Sorte, string SousSorte, int Grammage, string Coloris, decimal Laize, decimal Hauteur,
    decimal Prix, string Unite, decimal Epaisseur = 0, string UniteEpaisseur = "");

public sealed record ChoixPapier(PapierCatalogue? Code = null, PapierNonCodeSaisi? NonCode = null, bool SansPapier = false);

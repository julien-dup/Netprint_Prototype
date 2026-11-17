using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Moteur de calcul d'un devis (lot S2a) : port de Devis2017 DevisBLL (TraiteElement, TraitementTableaux,
// TraitementTableauxGache, TraitementPrecalculs, TraitementReponses, ValoriseDevis et méthodes A / B).
// Un moteur par calcul : il porte le référentiel de la société et la perte de fin de bobine du devis, et note
// les anomalies au lieu du journal Trace. Il ne modifie que le devis, jamais les objets du référentiel (partagés).
//
// CORRECTIONS (marquées dans le code) :
//   - précalculs : PRECALC de DEV100 (voir Precalculs.cs) et règle RPG « la boîte n'est renseignée que si elle
//     est à 0 » (Devis2017 écrasait toujours la saisie) ;
//   - recalcul de cadence : les réductions des rubriques étaient perdues (résultat de Concat ignoré) ;
//   - gâche automatique : une rubrique sans lien machine est ignorée (anomalie) au lieu de planter ; alignée sur
//     SPGAcetape de DEV100 (gâche variable = taux progressif − 100, gâche fixe des tableaux additionnée, expression
//     par pose / au mille) ;
//   - valorisation : les lignes de prépresse (31) et de façonnage (32) sont comptées, comme dans DEV100 ;
//   - une ligne dont la référence (opération, matière, sous-traitance) est introuvable n'est pas calculée
//     (anomalie) au lieu de planter ; code de précalcul ou de critère inconnu : anomalie au lieu de planter.
// Non repris : la trace « oracle » du port WinDev (OracleTrace).
// =====================================================================
public sealed class MoteurDevis(ReferentielDevis referentiel, decimal perteBobine = 0)
{
    private readonly List<string> _anomalies = [];
    private readonly HashSet<string> _dejaNotees = [];

    public IReadOnlyList<string> Anomalies => _anomalies;

    // Règle RPG (PRECALC) : un précalcul ne remplace la boîte que si elle vaut 0. Faux : comportement Devis2017.
    public bool PrecalculsSiBoiteVide { get; init; } = true;

    // Saisie (lot S3a) : équivalent de l'indicateur *IN31 de PRECALC (une donnée de l'élément a changé depuis la
    // sauvegarde) : les précalculs de l'élément remplacent alors les boîtes même si elles ne sont pas à 0.
    public Func<ElementDevis, bool>? PrecalculsForces { get; init; }

    // Saisie (lot S3a) : boîte saisie à la main par l'utilisateur (N, T, C, Q, D) : ni les tableaux ni les précalculs
    // ne la remplacent.
    public Func<LigneFabrication, char, bool>? BoiteSaisie { get; init; }

    private bool Protegee(LigneFabrication l, char boite) => BoiteSaisie?.Invoke(l, boite) == true;

    // Lot S5h : hypothèse automatique sans recalcul des cadences (cRecCad = 'N') : tableaux de cadence ignorés (TABMAC)
    public bool CadencesFigees { get; init; }

    private void Anomalie(string message)
    {
        if (_dejaNotees.Add(message)) _anomalies.Add(message);
    }

    // Référence de la ligne introuvable dans le paramétrage (la ligne ne peut pas être calculée)
    public static bool ReferenceManquante(LigneFabrication l) => l switch
    {
        LigneFabricationOperation o => o.operationMachine is null,
        LigneFabricationSousTraitance s => s.operationSousTraitance is null,
        _ => false,
    };

    private bool Calculable(ElementDevis e, LigneFabrication l)
    {
        if (l.regle is null) { Anomalie($"Élément {e.Id} : ligne {l.NumeroLigne} sans règle de calcul (non calculée)"); return false; }
        if (l is LigneFabricationSousTraitance && ReferenceManquante(l)) return false;   // non codée : calculée par CalculDev100 (CALS)
        if (ReferenceManquante(l)) { Anomalie($"Élément {e.Id} : ligne {l.NumeroLigne} ({l.GetType().Name[16..]}) sans référence au paramétrage (non calculée)"); return false; }
        return true;
    }

    // ---------- TraiteElement ----------
    public void TraiteElement(ElementDevis elmt)
    {
        // 1. Constitution de la rubrique d'impression si besoin
        if (elmt.ImpressionAConstituer)
        {
            elmt.LignesImpression.Clear();
            if (!elmt.SansImpression)
            {
                elmt.rubriqueImpression = ImpressionDevis.RubriqueImpression(referentiel, elmt, elmt.machineImpression);
                if (elmt.rubriqueImpression != null)
                {
                    // Lot S3c-5 (CALCAD de DEV100) : ligne de roulage sans nombre au modèle C50021 (LINBR = 0) :
                    // nombre de passages calculé (CALPAS), à la création de la ligne seulement
                    var passages = ImpressionDevis.Calpas(elmt, elmt.machineImpression);
                    foreach (var modele in elmt.rubriqueImpression.LignesDetail)
                    {
                        var ligneImpression = LigneFabricationFactory.CreateLigneFabrication(elmt, modele);
                        if (ligneImpression?.regle is { } regleImpression && passages != 0 && modele.Nombre == 0
                            && Array.IndexOf(RegleCalcul.ReglesDeRoulage, regleImpression.Id) >= 0)
                            ligneImpression.Nombre = passages;
                        if (ligneImpression is not null) elmt.LignesImpression.Add(ligneImpression);
                    }
                    elmt.ImpressionAValoriser = true;
                }
            }
            elmt.ImpressionAConstituer = false;
        }

        // 2. Suppression des rubriques marquées
        foreach (var etape in elmt.EtapesProcess)
            etape.RubriquesChoisies.RemoveAll(x => x.ASupprimer);

        // 3. Recalcul de la cadence des lignes de roulage
        if (elmt.CadenceARecalculer) RecalculerCadence(elmt);

        // 4. Gâche automatique (gâche progressive par étape, en partant de la dernière rubrique)
        if (elmt.devis?.typeProduit != null && elmt.devis.typeProduit.CalculGacheAutomatique) GacheAutomatique(elmt);

        // 5. Valorisation de la rubrique d'impression
        if (elmt.ImpressionAValoriser)
        {
            foreach (var ligne in elmt.LignesImpression)
            {
                if (!Calculable(elmt, ligne)) continue;
                if (ligne.regle.UtilisationTableau) TraitementTableaux(elmt, ligne, null);
                TraitementPrecalculs(elmt, ligne, null);
                // Lot S3c-5 : le nombre des lignes de roulage n'est plus remplacé à chaque calcul (DEV100 ne le
                // recalcule qu'à la création de la ligne, CALPAS si LINBR = 0) : celui de la ligne est gardé
                Calculer(elmt, ligne, "d'impression");
            }
        }

        // 6. Rubriques choisies : constitution du détail si besoin, puis valorisation
        foreach (var etape in elmt.EtapesProcess)
        {
            foreach (var rubc in etape.RubriquesChoisies)
            {
                if (rubc.DetailAConstituer)
                {
                    rubc.LignesFabrication.Clear();
                    var lien = rubc.rubrique?.LiensMachine.Where(x => !x.LieMachine || x.machine == elmt.machineImpression).ToList();
                    if (lien is { Count: 1 })
                    {
                        rubc.lienMachineUtilise = lien[0];
                        foreach (var modele in lien[0].LignesDetail)
                            if (LigneFabricationFactory.CreateLigneFabrication(elmt, modele) is { } l) rubc.LignesFabrication.Add(l);
                    }
                    else Anomalie($"Élément {elmt.Id} : aucun lien machine unique pour la rubrique {rubc.rubrique?.Id}");
                    rubc.DetailAConstituer = false;
                    rubc.AValoriser = true;
                }
                if (rubc.AValoriser && !rubc.ReponsesAdonner)
                {
                    foreach (var ligne in rubc.LignesFabrication)
                    {
                        if (!Calculable(elmt, ligne)) continue;
                        TraitementReponses(ligne, rubc);
                        if (ligne.regle.UtilisationTableau) TraitementTableaux(elmt, ligne, rubc);
                        TraitementPrecalculs(elmt, ligne, rubc);
                        Calculer(elmt, ligne, "");
                    }
                }
            }
        }
    }

    private void Calculer(ElementDevis elmt, LigneFabrication ligne, string nature)
    {
        try
        {
            ligne.Calcule();
        }
        catch (DivideByZeroException)
        {
            ligne.Resultat = 0;
            ligne.ResultatMP = 0;
            Anomalie($"Élément {elmt.Id} : division par zéro dans le calcul de la ligne {nature} {ligne.NumeroLigne}".Replace("  ", " "));
        }
    }

    // Lot S3c-4 : formule de DEV100 (CALCAD et réductions de SPDFAB, voir ImpressionDevis) au lieu de celle de
    // Devis2017 (cadence standard × abattement) ; puis tableau CAD de la section, comme avant
    public void RecalculerCadence(ElementDevis elmt)
    {
        if (elmt.SansImpression || elmt.machineImpression is null) return;
        var reductions = ImpressionDevis.ReductionsDe(elmt);
        var quantites = CalculDev100.Calntr(elmt, referentiel.GetPli);
        foreach (var item in elmt.LignesImpression.OfType<LigneFabricationOperation>()
                     .Where(l => l.regle != null && l.operationMachine != null && Array.IndexOf(RegleCalcul.ReglesDeRoulage, l.regle.Id) >= 0))
        {
            // CALCAD ; lot S5h : le tableau CAD de la section est lu par TABMAC à la valorisation (TraitementTableaux)
            item.Cadence = ImpressionDevis.CadenceRoulage(elmt, item, quantites, reductions);
        }
    }

    // Gâche automatique (SPGAcetape de DEV100, type de produit TPGACA = 'O') : rubriques qui ont une séquence de gâche
    // (LCNSEQ <> 0) et des lignes, de la plus grande séquence à la plus petite : taux de gâche variable progressif
    // (produit des 100 + taux) et gâche fixe cumulée des rubriques qui suivent.
    // ÉCART restant : la rubrique d'impression (99999 : LIPGAV, LIGACG, LIGACH) n'entre pas dans le cumul.
    internal void GacheAutomatique(ElementDevis elmt)
    {
        var rubs = new List<RubriqueChoisie>();
        foreach (var r in elmt.EtapesProcess.OrderBy(e => e.Ordre).SelectMany(e => e.RubriquesChoisies))
        {
            if (r.lienMachineUtilise is null)
            {
                if (r.rubrique is not null)
                    Anomalie($"Élément {elmt.Id} : rubrique {r.rubrique.Id} sans lien machine, ignorée dans la gâche automatique");
                continue;   // lignes hors rubrique : pas de gâche d'étape
            }
            if (r.lienMachineUtilise.SequenceGache != 0 && r.LignesFabrication.Count > 0) rubs.Add(r);
        }
        rubs = [.. rubs.OrderBy(r => r.lienMachineUtilise.SequenceGache)];   // sorta rgv (n° de séquence en tête)
        decimal tauxProgressif = 100.0M;   // tauxProg 8,4
        decimal perteFixeProgressive = 0;  // perteFixeProg 7,0

        for (int i = rubs.Count - 1; i >= 0; i--)
        {
            var lien = rubs[i].lienMachineUtilise;
            // Tableaux de calcul : gâche fixe = somme des résultats (à partir de 0), taux variable = produit (à partir de 1)
            decimal gacheFixe = lien.GacheFixeEtape;
            decimal tauxGache = decimal.Round(lien.GacheVariableEtape, 1, MidpointRounding.ToZero);   // gvpgav 4,1
            if (!string.IsNullOrEmpty(lien.CodeRechercheTableauGacheFixe?.Trim()))
                gacheFixe = TraitementTableauxGache(rubs[i], lien.CodeRechercheTableauGacheFixe, cumul: true);
            if (!string.IsNullOrEmpty(lien.CodeRechercheTableauGacheVariable?.Trim()))
                tauxGache = TraitementTableauxGache(rubs[i], lien.CodeRechercheTableauGacheVariable);

            // Expression de la gâche fixe (LCEXPG) : 2 = par pose, 3 = au mille de la hauteur de tirage (gvperf 10,4)
            var hauteurTirage = elmt.formatTirage?.Hauteur ?? 0;
            switch ((lien.ExpressionGacheFixe ?? "").Trim())
            {
                case "2" when elmt.Poses > 0: gacheFixe = decimal.Round(gacheFixe / elmt.Poses, 4, MidpointRounding.ToZero); break;
                case "3" when hauteurTirage > 0: gacheFixe = decimal.Round(gacheFixe * 1000 / hauteurTirage, 4, MidpointRounding.ToZero); break;
            }

            // Coefficient : réponse de la rubrique (coeffgache 8,2)
            var option = (lien.ReponseMultiplieLaGacheFixe ?? "").Trim();
            decimal coeffGacheFixe = option is "1" or "2" or "3" or "4" or "5" ? rubs[i].Reponses[option[0] - '1'] : 1;

            tauxProgressif = decimal.Round(tauxProgressif * (100.0M + tauxGache) / 100.0M, 4, MidpointRounding.ToZero);
            rubs[i].GacheFixe = (int)perteFixeProgressive;
            perteFixeProgressive = decimal.Truncate(perteFixeProgressive + gacheFixe * coeffGacheFixe);
            rubs[i].TauxGacheVariable = decimal.Round(tauxProgressif, 1, MidpointRounding.AwayFromZero);   // TNPGAV 4,1 : z-add(h)
        }

        // e4gacv (3,0) : sub(h) 100 ; comme le RPG, les chiffres au-delà de 3 sont perdus (DDGACV NUMERIC(3,0))
        elmt.GacheVariable = decimal.Round(tauxProgressif - 100, 0, MidpointRounding.AwayFromZero) % 1000;
        elmt.ToursGacheFixe = (int)perteFixeProgressive;
    }

    // Lecture d'un tableau de calcul : abscisse (sauf tableau spécial) et ordonnée selon leurs critères
    private decimal Lire(TableauCalcul tabc, ElementDevis elmt, RubriqueChoisie? rubc)
    {
        decimal abs = 0.0M;
        if (!tabc.Special) abs = Critere(tabc.critereX, elmt, rubc);
        decimal ord = Critere(tabc.critereY, elmt, rubc);
        return tabc.GetResult(abs, ord);
    }

    private decimal Critere(string? code, ElementDevis elmt, RubriqueChoisie? rubc)
    {
        var v = CriteresTableau.Valeur(code, elmt, rubc, perteBobine);
        if (v is null) Anomalie($"Critère de tableau « {code?.Trim()} » inconnu (valeur 0)");
        return v ?? 0;
    }

    // ---------- TraitementTableaux (lot S5h : TABMAC de DEV100, voir TableauxMachine) ----------
    public void TraitementTableaux(ElementDevis elmt, LigneFabrication ligne, RubriqueChoisie? rubc)
    {
        var regle = ligne.regle.Id;
        var reference = ligne.GetReference();
        var v = new ValeursTableau
        {
            Cadence = ligne.Cadence, Quantite = ligne.Quantite, Temps = ligne.TempsUnitaire, Nombre = ligne.Nombre, Diviseur = ligne.Diviseur,
            PrixFixe = ligne switch { LigneFabricationMatiere m => m.PrixAchat, LigneFabricationSousTraitance s => s.PrixFixe, _ => 0 },
            PrixProportionnel = ligne is LigneFabricationSousTraitance st ? st.PrixProp : 0,
        };
        // Cadence inchangée depuis les tableaux du calcul précédent : on repart de celle d'avant les tableaux
        if (ligne.CadenceApresTableaux == ligne.Cadence && ligne.CadenceAvantTableaux is { } avant) v.Cadence = avant;
        var avantTableaux = v.Cadence;
        var prixFixe = v.PrixFixe;
        var prixProportionnel = v.PrixProportionnel;

        void LireTableau(TableauCalcul t)
        {
            var x = t.Special ? 0 : Critere(t.critereX, elmt, rubc);
            var y = Critere(t.critereY, elmt, rubc);
            // Ligne forcée (TNMDIF = '*') : tableau relu seulement si un de ses critères a changé depuis l'ouverture (critères
            // mémorisés au premier calcul, fait à l'ouverture du devis) ; comme TABMAC, tableau par tableau, et sans retour à la
            // valeur forcée si le critère revient à sa valeur d'origine. Réponses et précalculs : non concernés ici
            if (ligne.Forcee)
            {
                var cle = $"{t.reference}|{t.regle?.Id}|{t.Sequence}";
                if (!ligne.CriteresTableaux.TryGetValue(cle, out var initiaux))
                {
                    ligne.CriteresTableaux[cle] = (x, y);
                    return;
                }
                if (initiaux == (x, y)) return;
            }
            TableauxMachine.Lire(t, x, y, v, CadencesFigees);
        }
        var tableaux = referentiel.TableauxCalculDe(regle, reference);
        if (tableaux.Count > 0)
            foreach (var t in tableaux) LireTableau(t);
        else if ((ligne.regle.TypeLigne ?? "").Trim() == "O" && reference.Length == 6)
        {
            var section = reference[..3];
            TableauxMachine.Enchainer(code => referentiel.PremierTableauCalcul(regle, section + code), LireTableau, v, CadencesFigees);
            var generique = referentiel.PremierTableauCalcul(regle, "***" + reference[3..])
                ?? referentiel.PremierTableauCalcul(regle, section + "***");
            if (generique is not null) LireTableau(generique);
        }

        if (!Protegee(ligne, 'N')) ligne.Nombre = v.Nombre;
        if (!Protegee(ligne, 'T')) ligne.TempsUnitaire = v.Temps;
        if (!Protegee(ligne, 'C')) ligne.Cadence = v.Cadence;
        if (!Protegee(ligne, 'Q')) ligne.Quantite = v.Quantite;
        if (!Protegee(ligne, 'D')) ligne.Diviseur = v.Diviseur;
        if (ligne is LigneFabricationMatiere lm && v.PrixFixe != prixFixe) lm.PrixAchat = v.PrixFixe;
        if (ligne is LigneFabricationSousTraitance ls)
        {
            if (v.PrixFixe != prixFixe) ls.PrixFixe = v.PrixFixe;
            if (v.PrixProportionnel != prixProportionnel) ls.PrixProp = v.PrixProportionnel;
        }
        ligne.CadenceAvantTableaux = avantTableaux;
        ligne.CadenceApresTableaux = ligne.Cadence;
    }

    // ---------- TraitementTableauxGache ----------
    // Résultats positifs des tableaux du code : multipliés à partir de 1 (taux de gâche variable, gvpgav), ou additionnés
    // à partir de 0 avec cumul (gâche fixe, gvperf)
    public decimal TraitementTableauxGache(RubriqueChoisie rubc, string code, bool cumul = false)
    {
        var tableaux = referentiel.GetTableauxCalculPourGache(code);
        if (tableaux == null) return 0.0M;
        decimal res = cumul ? 0.0M : 1.0M;
        foreach (var tabc in tableaux)
        {
            var rest = Lire(tabc, rubc.etape.element, rubc);
            if (rest > 0.0M) res = cumul ? res + rest : decimal.Round(res * rest, 1, MidpointRounding.ToZero);   // mult dans gvpgav 4,1
        }
        return res;
    }

    // ---------- TraitementPrecalculs ----------
    public void TraitementPrecalculs(ElementDevis elmt, LigneFabrication ligne, RubriqueChoisie? rubc)
    {
        var r = ligne.regle;
        bool force = PrecalculsForces?.Invoke(elmt) == true;
        ligne.Nombre = Precalcul(r.PrecalculNombre, ligne.Nombre, elmt, rubc, force && !Protegee(ligne, 'N'), Protegee(ligne, 'N'));
        ligne.TempsUnitaire = Precalcul(r.PrecalculTemps, ligne.TempsUnitaire, elmt, rubc, force && !Protegee(ligne, 'T'), Protegee(ligne, 'T'));
        ligne.Cadence = Precalcul(r.PrecalculCadence, ligne.Cadence, elmt, rubc, force && !Protegee(ligne, 'C'), Protegee(ligne, 'C'));
        ligne.Quantite = Precalcul(r.PrecalculQuantite, ligne.Quantite, elmt, rubc, force && !Protegee(ligne, 'Q'), Protegee(ligne, 'Q'));
        ligne.Diviseur = Precalcul(r.PrecalculDiviseur, ligne.Diviseur, elmt, rubc, force && !Protegee(ligne, 'D'), Protegee(ligne, 'D'));
    }

    private decimal Precalcul(string? code, decimal boite, ElementDevis elmt, RubriqueChoisie? rubc, bool force = false, bool protegee = false)
    {
        code = code?.Trim();
        if (string.IsNullOrEmpty(code) || protegee) return boite;
        var v = Precalculs.Calculer(code, elmt, rubc, perteBobine);
        if (v is null)
        {
            Anomalie($"Précalcul « {code} » inconnu de DEV100 (boîte inchangée)");
            return boite;
        }
        // CORRECTION (PRECALC de DEV100) : la saisie n'est remplacée que si la boîte est à 0
        return !PrecalculsSiBoiteVide || force || boite == 0 ? v.Value : boite;
    }

    // ---------- TraitementReponses ----------
    public void TraitementReponses(LigneFabrication ligne, RubriqueChoisie rubc)
    {
        // Code matière éventuel donné par une réponse
        if (ligne is LigneFabricationMatiere m && m.ReponseMatiere > 0)
        {
            int codeMat = (int)rubc.Reponses[m.ReponseMatiere - 1];
            // Revue du 17/11 : matière remplacée seulement quand la réponse change ; même code (ligne enregistrée, matière
            // supprimée comprise) : gardée avec le prix et le coefficient de la ligne (DDPXFP, DDCOEF)
            if (m.matiere?.Id != codeMat)
            {
                m.matiere = referentiel.GetMatiere(codeMat);
                if (m.matiere != null)
                {
                    m.PrixAchat = m.matiere.PrixAchat;
                    m.Coefficient = m.matiere.Coefficient;
                }
            }
        }
        var r = ligne.regle;
        if (r.UtilisationNombre && ligne.ReponseNombre > 0) ligne.Nombre = rubc.Reponses[ligne.ReponseNombre - 1];
        if (r.UtilisationTemps && ligne.ReponseTemps > 0) ligne.TempsUnitaire = rubc.Reponses[ligne.ReponseTemps - 1];
        if (r.UtilisationCadence && ligne.ReponseCadence > 0) ligne.Cadence = rubc.Reponses[ligne.ReponseCadence - 1];
        if (r.UtilisationQuantite && ligne.ReponseQuantite > 0) ligne.Quantite = rubc.Reponses[ligne.ReponseQuantite - 1];
        if (r.UtilisationDiviseur && ligne.ReponseDiviseur > 0) ligne.Diviseur = rubc.Reponses[ligne.ReponseDiviseur - 1];
    }

    // Toutes les lignes d'un élément (impression et rubriques)
    public static IEnumerable<LigneFabrication> Lignes(ElementDevis e) =>
        e.LignesImpression.Concat(e.EtapesProcess.SelectMany(x => x.RubriquesChoisies).SelectMany(r => r.LignesFabrication));

    // Éléments du devis, avec la prépresse et le façonnage
    public static IEnumerable<ElementDevis> TousLesElements(Devis d) =>
        d.Elements.Concat(new[] { d.Prepresse, d.Faconnage }.Where(x => x != null));

    // ---------- ValoriseDevis : pied du devis ----------
    public void ValoriseDevis(Devis dev)
    {
        dev.TotalValeurMachine = 0.0M;
        dev.TotalValeurMainOeuvre = 0.0M;
        dev.TotalValeurMatiere = 0.0M;
        dev.TotalValeurSousTraitance = 0.0M;
        dev.TotalValeurSupport = 0.0M;
        dev.TotalValeurTransport = 0.0M;
        dev.TotalPoidsSupport = 0.0M;

        // CORRECTION : les lignes de prépresse (31) et de façonnage (32) sont comptées (Devis2017 les oubliait)
        foreach (var elm in TousLesElements(dev))
        {
            foreach (var ligf in Lignes(elm))
            {
                if (ReferenceManquante(ligf)) continue;
                switch (ligf)
                {
                    case LigneFabricationMatiere: dev.TotalValeurMatiere += ligf.Valeur; break;
                    case LigneFabricationSousTraitance: dev.TotalValeurSousTraitance += ligf.Valeur; break;
                    case LigneFabricationOperation o:
                        dev.TotalValeurMachine += o.ValeurMachine;
                        dev.TotalValeurMainOeuvre += o.ValeurMainOeuvre;
                        break;
                }
            }
            if (elm.Id is 31 or 32) continue;   // pas de papier sur les pseudo-éléments
            dev.TotalValeurSupport += elm.ValeurSupport;
            dev.TotalPoidsSupport += elm.PoidsAchete;
        }

        var param = referentiel.Parametre;
        dev.TauxManutention = param.TauxManutention;
        dev.TauxFraisGeneraux = param.TauxFGPapierOuMethodeB;
        dev.MontantFraisManutention = Decimal.Round(dev.TotalPoidsSupport * dev.TauxManutention, 2);

        // Frais de stockage et financiers
        dev.TauxFraisFinanciers = 0.0M;
        dev.TauxFraisStockage = 0.0M;
        if (dev.FractionLivraisons > 1)
        {
            dev.TauxFraisStockage = (((dev.FractionLivraisons - 1) * dev.EspacementMois) / 2.0M) * param.TauxFraisStockageParMois;
            if (dev.ModeFacturation == "1")
                dev.TauxFraisFinanciers = (((dev.FractionLivraisons - 1) * dev.EspacementMois) / 2.0M) * param.TauxFraisFinanciersParMois;
        }

        // Majoration selon les conditions de règlement
        dev.TauxFraisCR = 0.0M;
        // CORRECTION : 120 jours ou plus, comme DEV100 (Devis2017 ne majorait qu'à 120 jours exactement)
        if (dev.tiers?.Reglement is { } r)
            dev.TauxFraisCR = CalculDev100.MajorationReglement(r.NombreDeJours, r.JourEcheance,
                param.MajorationCR60, param.MajorationCR90, param.MajorationCR120);

        if (param.MethodeCoefficient == "B") ValoriseMethodeB(dev, param);
        else ValoriseMethodeA(dev, param);
    }

    private static decimal SommeTaux(Devis dev) =>
        dev.TauxFraisCR + dev.TauxFraisFinanciers + dev.TauxFraisStockage + dev.TauxHonoraires
        + (dev.tiers?.TauxEscompte ?? 0) + (dev.tiers?.TauxRistourne ?? 0);

    private static void ValoriseMethodeB(Devis dev, ParametresGeneraux param)
    {
        dev.PVMini = 0.0M;
        dev.PVConseille = 0.0M;
        decimal sommeTaux = SommeTaux(dev);
        decimal tauxPVMini = (1.0M / (param.TauxPVMini / 100.0M + 1)) - sommeTaux / 100.0M;
        decimal tauxPVConseille = (1.0M / (param.TauxPVConseille / 100.0M + 1)) - sommeTaux / 100.0M;
        if (tauxPVMini > 0) dev.PVMini = dev.MontantBase100 / tauxPVMini;
        if (tauxPVConseille > 0) dev.PVConseille = dev.MontantBase100 / tauxPVConseille;

        decimal pv = dev.PVRemisQuantite > 0 ? dev.PVRemisQuantite : dev.PVConseille;
        decimal diviseur = dev.MontantBase100 + pv * (sommeTaux / 100.0M);
        decimal ratio = diviseur != 0 ? pv / diviseur : 0;

        // Taux de commission théorique selon le ratio
        decimal tauxCommission = 0.0M;
        if (ratio >= param.ratiosPV100[9]) tauxCommission = param.tauxCommission[9];
        for (int i = 0; i < 9; i++)
        {
            if (ratio <= param.ratiosPV100[i]) { tauxCommission = param.tauxCommission[i]; break; }
        }
        if (dev.representant != null) tauxCommission *= dev.representant.coefficient;

        dev.MontantFraisGeneraux = Decimal.Round(pv * param.TauxFGPapierOuMethodeB / 100.0M, 2);
        dev.MontantFraisEscompte = Decimal.Round(pv * (dev.tiers?.TauxEscompte ?? 0) / 100.0M, 2);
        dev.MontantFraisRistourne = Decimal.Round(pv * (dev.tiers?.TauxRistourne ?? 0) / 100.0M, 2);
        dev.MontantFraisFinanciers = Decimal.Round(pv * dev.TauxFraisFinanciers / 100.0M, 2);
        dev.MontantFraisStockage = Decimal.Round(pv * dev.TauxFraisStockage / 100.0M, 2);
        dev.MontantFraisCR = Decimal.Round(pv * dev.TauxFraisCR / 100.0M, 2);
        dev.MontantFraisCommerciaux = Decimal.Round(pv * (dev.TauxHonoraires + tauxCommission) / 100.0M, 2) + dev.MontantHonoraires;
    }

    private static void ValoriseMethodeA(Devis dev, ParametresGeneraux param)
    {
        dev.PVMini = 0.0M;
        dev.PVConseille = 0.0M;
        dev.MontantFraisGeneraux = Decimal.Round(dev.TotalValeurSupport * param.TauxFGPapierOuMethodeB / 100.0M, 2)
                                 + Decimal.Round(dev.TotalValeurMachine * param.TauxFGMachine / 100.0M, 2)
                                 + Decimal.Round(dev.TotalValeurMainOeuvre * param.TauxFGMainOeuvre / 100.0M, 2)
                                 + Decimal.Round(dev.TotalValeurMatiere * param.TauxFGMatiere / 100.0M, 2)
                                 + Decimal.Round(dev.TotalValeurSousTraitance * param.TauxFGSousTraitance / 100.0M, 2);

        decimal sommeTaux = SommeTaux(dev);
        decimal tauxPVMini = (1.0M / (param.TauxPVMini / 100.0M + 1)) - sommeTaux / 100.0M;
        decimal tauxPVConseille = (1.0M / (param.TauxPVConseille / 100.0M + 1)) - sommeTaux / 100.0M;
        if (tauxPVMini > 0) dev.PVMini = dev.MontantBase100 / tauxPVMini;
        if (tauxPVConseille > 0) dev.PVConseille = dev.MontantBase100 / tauxPVConseille;

        decimal pv = dev.PVRemisQuantite > 0 ? dev.PVRemisQuantite : dev.PVConseille;
        dev.MontantFraisEscompte = Decimal.Round(pv * (dev.tiers?.TauxEscompte ?? 0) / 100.0M, 2);
        dev.MontantFraisRistourne = Decimal.Round(pv * (dev.tiers?.TauxRistourne ?? 0) / 100.0M, 2);
        dev.MontantFraisFinanciers = Decimal.Round(pv * dev.TauxFraisFinanciers / 100.0M, 2);
        dev.MontantFraisStockage = Decimal.Round(pv * dev.TauxFraisStockage / 100.0M, 2);
        dev.MontantFraisCR = Decimal.Round(pv * dev.TauxFraisCR / 100.0M, 2);
        dev.MontantFraisCommerciaux = Decimal.Round(pv * (dev.TauxHonoraires + dev.TauxCommRep) / 100.0M, 2) + dev.MontantHonoraires;
    }
}

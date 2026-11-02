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
//   - gâche automatique : une rubrique sans lien machine est ignorée (anomalie) au lieu de planter ;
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
                elmt.rubriqueImpression = referentiel.GetRubriqueImpression(elmt.machineImpression.Id, elmt.CouleursRecto,
                    elmt.CouleursVerso, elmt.CouleursBascule);
                if (elmt.rubriqueImpression != null)
                {
                    foreach (var modele in elmt.rubriqueImpression.LignesDetail)
                        elmt.LignesImpression.Add(LigneFabricationFactory.CreateLigneFabrication(elmt, modele));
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
                // Lignes de roulage (RO, RM, RP) : nombre = nombre de passages d'impression
                if (Array.IndexOf(RegleCalcul.ReglesDeRoulage, ligne.regle.Id) >= 0)
                    ligne.Nombre = elmt.NombreDePassagesImpression;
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
                            rubc.LignesFabrication.Add(LigneFabricationFactory.CreateLigneFabrication(elmt, modele));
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

    private void RecalculerCadence(ElementDevis elmt)
    {
        int perte = 0;
        decimal pourcentCumul = 100.0M, pourcentLimite = 0.0M;
        int cadenceMaxi = 999999;

        // CORRECTION : Devis2017 appelait Concat sans garder le résultat, les réductions étaient toujours ignorées
        var reductions = elmt.EtapesProcess.SelectMany(x => x.RubriquesChoisies).Where(x => x.ReductionCadence > 0).ToList();
        foreach (var item in reductions)
        {
            switch (item.typeReductionCadence)
            {
                case "P": perte += item.ReductionCadence; break;
                case "R": pourcentCumul = pourcentCumul * item.ReductionCadence / 100.0M; break;
                case "S": if (pourcentLimite < item.ReductionCadence) pourcentLimite = item.ReductionCadence; break;
                case "L": if (item.ReductionCadence < cadenceMaxi) cadenceMaxi = item.ReductionCadence; break;
            }
        }

        foreach (var item in elmt.LignesImpression.OfType<LigneFabricationOperation>()
                     .Where(l => l.regle != null && l.operationMachine != null && Array.IndexOf(RegleCalcul.ReglesDeRoulage, l.regle.Id) >= 0))
        {
            int cadenceDeBase = item.operationMachine.CadenceStandard;
            int abattement = elmt.machineImpression.GetAbattementCadence(elmt.support.grammage, elmt.ToursUtiles);
            decimal cad0 = cadenceDeBase * abattement / 100.0M;
            decimal cad1 = (cad0 * pourcentCumul / 100.0M) - perte;
            decimal cad2 = cad0 * (100 - pourcentLimite) / 100.0M;
            item.Cadence = (int)Math.Min(Math.Min(cad1, cad2), cadenceMaxi);

            // Tableau CAD de la section
            var tableaux = referentiel.GetTableauCalcul(item.regle.Id, string.Concat(item.operationMachine.section.Id, "CAD"));
            if (tableaux == null) continue;
            foreach (var tabc in tableaux)
            {
                var rest = Lire(tabc, elmt, null);
                if (rest > 0.0M) item.Cadence = rest;
            }
        }
    }

    private void GacheAutomatique(ElementDevis elmt)
    {
        var rubs = elmt.EtapesProcess.OrderBy(e => e.Ordre).SelectMany(e => e.RubriquesChoisies).ToList();
        decimal tauxProgressif = 100.0M;
        int perteFixeProgressive = 0;

        for (int i = rubs.Count - 1; i >= 0; i--)
        {
            var lien = rubs[i].lienMachineUtilise;
            if (lien is null && rubs[i].rubrique is null) continue;   // lignes hors rubrique : pas de gâche d'étape
            if (lien is null)
            {
                Anomalie($"Élément {elmt.Id} : rubrique {rubs[i].rubrique?.Id} sans lien machine, ignorée dans la gâche automatique");
                continue;
            }
            int gacheFixe = lien.GacheFixeEtape;
            decimal tauxGache = lien.GacheVariableEtape;
            if (!string.IsNullOrEmpty(lien.CodeRechercheTableauGacheFixe?.Trim()))
                gacheFixe = (int)TraitementTableauxGache(rubs[i], lien.CodeRechercheTableauGacheFixe);
            if (!string.IsNullOrEmpty(lien.CodeRechercheTableauGacheVariable?.Trim()))
                tauxGache = TraitementTableauxGache(rubs[i], lien.CodeRechercheTableauGacheVariable);

            int coeffGacheFixe = lien.ReponseMultiplieLaGacheFixe switch
            {
                "1" => (int)rubs[i].Reponses[0],
                "2" => (int)rubs[i].Reponses[1],
                "3" => (int)rubs[i].Reponses[2],
                "4" => (int)rubs[i].Reponses[3],
                "5" => (int)rubs[i].Reponses[4],
                _ => 1,
            };

            tauxProgressif = tauxProgressif * (100.0M + tauxGache) / 100.0M;
            rubs[i].GacheFixe = perteFixeProgressive;
            perteFixeProgressive += gacheFixe * coeffGacheFixe;
            rubs[i].TauxGacheVariable = tauxProgressif;
        }

        elmt.GacheVariable = tauxProgressif;
        elmt.ToursGacheFixe = perteFixeProgressive;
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

    // ---------- TraitementTableaux ----------
    public void TraitementTableaux(ElementDevis elmt, LigneFabrication ligne, RubriqueChoisie? rubc)
    {
        var tableaux = referentiel.GetTableauCalcul(ligne.regle.Id, ligne.GetReference());
        if (tableaux == null) return;
        foreach (var tabc in tableaux)
        {
            var rest = Lire(tabc, elmt, rubc);
            if (rest == -1.0M) continue;
            switch (tabc.TypeResultat)
            {
                case "N" when !Protegee(ligne, 'N'): ligne.Nombre = rest; break;
                case "T" when !Protegee(ligne, 'T'): ligne.TempsUnitaire = rest; break;
                case "C" when !Protegee(ligne, 'C'): ligne.Cadence = rest; break;
                case "Q" when !Protegee(ligne, 'Q'): ligne.Quantite = rest; break;
                case "D" when !Protegee(ligne, 'D'): ligne.Diviseur = rest; break;
            }
        }
    }

    // ---------- TraitementTableauxGache ----------
    public decimal TraitementTableauxGache(RubriqueChoisie rubc, string code)
    {
        var tableaux = referentiel.GetTableauxCalculPourGache(code);
        if (tableaux == null) return 0.0M;
        decimal res = 1.0M;
        foreach (var tabc in tableaux)
        {
            var rest = Lire(tabc, rubc.etape.element, rubc);
            if (rest > 0.0M) res *= rest;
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
            m.matiere = referentiel.GetMatiere(codeMat);
            if (m.matiere != null)
            {
                m.PrixAchat = m.matiere.PrixAchat;
                m.Coefficient = m.matiere.Coefficient;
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
        if (dev.tiers?.Reglement != null)
        {
            switch (dev.tiers.Reglement.NombreDeJours)
            {
                case 120: dev.TauxFraisCR = param.MajorationCR120; break;
                case 90: dev.TauxFraisCR = param.MajorationCR90; break;
                case 60: dev.TauxFraisCR = param.MajorationCR60; break;
                case 45: dev.TauxFraisCR = param.MajorationCR60; break;
                case 30:
                    if (dev.tiers.Reglement.JourEcheance is 31 or 15) dev.TauxFraisCR = param.MajorationCR60;
                    break;
            }
        }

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

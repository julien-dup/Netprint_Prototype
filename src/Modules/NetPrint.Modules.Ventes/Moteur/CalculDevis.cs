using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Calcul complet d'un devis en mémoire (lot S3a, saisie en simulation) : même enchaînement que le recalcul à blanc
// « Complet » validé au lot S2 (réponses, tableaux, précalculs, gâche automatique, puis CALNTR, SPPROP, CALO / CALM /
// CALS, papier SPPIED et pied SPRECA), mais sur le devis tel que l'utilisateur l'a modifié, sans comparaison.
// Rien n'est écrit.
// À terme, RecalculABlanc s'appuiera sur ce calcul (aujourd'hui il garde le sien, validé par le golden master).
// =====================================================================
public sealed record ResultatCalculDevis(
    IReadOnlyDictionary<ElementDevis, QuantitesElement> Quantites,
    IReadOnlyDictionary<LigneFabrication, ResultatLigne> Lignes,
    IReadOnlyDictionary<ElementDevis, PapierElement> Papiers,
    decimal Port, decimal Papier, decimal Matieres, decimal SousTraitance, decimal Ateliers, decimal Pra,
    ResultatPied? Pied, IReadOnlyList<string> Anomalies,
    decimal PoidsPapier = 0);   // DEPOIP : T2(Σ tours × poids de la feuille), lot S4a

// Taux horaires (machine, main d'œuvre) retenus pour valoriser une opération
public delegate (decimal Machine, decimal MainOeuvre) TauxOperation(LigneFabrication ligne);

public static class CalculDevis
{
    public static ResultatCalculDevis Executer(Devis devis, ReferentielDevis referentiel, decimal perteBobine,
        decimal port, TauxPiedEnregistres? taux, TauxOperation tauxOperation,
        Func<ElementDevis, bool>? precalculsForces = null, Func<LigneFabrication, char, bool>? boiteSaisie = null)
    {
        var moteur = new MoteurDevis(referentiel, perteBobine) { PrecalculsForces = precalculsForces, BoiteSaisie = boiteSaisie };
        var anomalies = new List<string>();
        var elements = MoteurDevis.TousLesElements(devis).ToList();

        // 1. Réponses, tableaux, précalculs et gâche automatique (TraiteElement)
        foreach (var e in elements)
        {
            e.ImpressionAConstituer = false;
            e.CadenceARecalculer = false;
            e.ImpressionAValoriser = e.LignesImpression.Count > 0;
            foreach (var rubc in e.EtapesProcess.SelectMany(x => x.RubriquesChoisies))
            {
                rubc.DetailAConstituer = false;
                rubc.ReponsesAdonner = false;
                rubc.AValoriser = true;
            }
            moteur.TraiteElement(e);
        }

        // 2. Quantités des éléments (CALNTR) et totaux du devis (E9)
        var quantites = new Dictionary<ElementDevis, QuantitesElement>();
        foreach (var e in devis.Elements)
        {
            var q = CalculDev100.Calntr(e);
            if (q.FormatOuvertNonCalcule) anomalies.Add($"Élément {e.Id} : format ouvert non saisi, son calcul (SPFMOU) n'est pas porté");
            quantites[e] = q;
        }
        var e9 = CalculDev100.Agregat(quantites.Values);

        // 3. Lignes (SPPROP, CALO / CALM / CALS) et cumuls du pied
        var lignes = new Dictionary<LigneFabrication, ResultatLigne>();
        decimal matieres = 0, sousTraitance = 0, ateliers = 0, machine = 0, mainOeuvre = 0;
        foreach (var e in elements)
        {
            var q = quantites.TryGetValue(e, out var qe) ? qe : QuantitesElement.Vide;
            foreach (var l in MoteurDevis.Lignes(e))
            {
                if (l.regle is null || (MoteurDevis.ReferenceManquante(l) && l is not LigneFabricationSousTraitance)) continue;
                var (tm, tmo) = tauxOperation(l);
                ResultatLigne res;
                try { res = CalculDev100.Calculer(l, e, q, e9, tm + tmo); }
                catch (DivideByZeroException)
                {
                    anomalies.Add($"Élément {e.Id} : division par zéro dans le calcul de la ligne {l.NumeroLigne}");
                    continue;
                }
                l.BaseCalcul = res.Base;
                l.BaseCalculMP = res.BaseMp;
                l.Resultat = res.Resultat;
                l.ResultatMP = res.ResultatMp;
                lignes[l] = res;
                switch (l)
                {
                    case LigneFabricationMatiere: matieres += res.Valeur; break;
                    case LigneFabricationSousTraitance when res.Resultat > 0: sousTraitance += res.Valeur; break;
                    case LigneFabricationOperation:
                        ateliers += res.Valeur;
                        machine += CalculDev100.T(res.Resultat * tm, 2);
                        mainOeuvre += CalculDev100.T(res.Resultat * tmo, 2);
                        break;
                }
            }
        }

        // 4. Papier (SPPIED)
        var papiers = new Dictionary<ElementDevis, PapierElement>();
        decimal papier = 0, papierFg = 0, poidsAchete = 0;
        foreach (var e in devis.Elements)
        {
            var p = CalculDev100.Papier(e, quantites[e], perteBobine);
            if (p is null) continue;
            papiers[e] = p;
            if (p.Compte) papier += p.ValeurAchetee;
            if (p.Provenance is not ("C" or "S")) papierFg += p.ValeurAchetee;
            poidsAchete += p.PoidsAchete;
        }
        decimal pra = port + papier + matieres + sousTraitance + ateliers;

        // 5. Pied (méthodes A et F)
        var par = referentiel.Parametre;
        ResultatPied? pied = taux is null ? null : CalculDev100.Pied(new EntreesPied(par.MethodeCoefficient?.Trim() ?? "", port, papier, papierFg,
            matieres, sousTraitance, machine, mainOeuvre, ateliers, poidsAchete,
            [par.TauxFGPapierOuMethodeB, par.TauxFGMainOeuvre, par.TauxFGMachine, par.TauxFGSousTraitance, par.TauxFGMatiere,
             par.TauxPVMini, par.TauxPVConseille, par.MajorationCR60, par.MajorationCR90, par.MajorationCR120],
            taux, devis.Quantite, devis.uniteVente?.DiviseurQuantite ?? 0));
        if (pied is { MethodePortee: false }) anomalies.Add($"Méthode de calcul {par.MethodeCoefficient?.Trim()} : pied non encore porté (seuls A et F le sont)");

        decimal poidsPapier = CalculDev100.T(quantites.Values.Where(q => !q.SansPapier).Sum(q => q.Ntr * q.Pdfp), 2);
        return new ResultatCalculDevis(quantites, lignes, papiers, port, papier, matieres, sousTraitance, ateliers, pra, pied,
            moteur.Anomalies.Concat(anomalies).ToList(), poidsPapier);
    }
}

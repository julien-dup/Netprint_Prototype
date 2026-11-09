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
    decimal PoidsPapier = 0,    // DEPOIP : T2(Σ tours × poids de la feuille), lot S4a
    ResultatPort? Livraisons = null,    // port recalculé comme DEV100 (lot S3b-1)
    IReadOnlyList<PosteMarge>? Postes = null);   // lot S5d : postes du F17 (coefficients de marge par poste)

// Taux horaires (machine, main d'œuvre) retenus pour valoriser une opération
public delegate (decimal Machine, decimal MainOeuvre) TauxOperation(LigneFabrication ligne);

public static class CalculDevis
{
    private static decimal T(decimal v, int d) => CalculDev100.T(v, d);

    public static ResultatCalculDevis Executer(Devis devis, ReferentielDevis referentiel, decimal perteBobine,
        decimal port, TauxPiedEnregistres? taux, TauxOperation tauxOperation,
        Func<ElementDevis, bool>? precalculsForces = null, Func<LigneFabrication, char, bool>? boiteSaisie = null,
        IReadOnlyList<LivraisonPort>? livraisons = null, decimal poidsEnregistre = 0, bool livraisonsModifiees = false,
        bool cadencesFigees = false)
    {
        var moteur = new MoteurDevis(referentiel, perteBobine)
            { PrecalculsForces = precalculsForces, BoiteSaisie = boiteSaisie, CadencesFigees = cadencesFigees };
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
            var q = CalculDev100.Calntr(e, referentiel.GetPli);
            if (q.FormatOuvertNonCalcule) anomalies.Add($"Élément {e.Id} : format ouvert non saisi et non calculé par le type de pli « {(e.TypePli ?? "").Trim()} » / {e.Pages} pages (absent de la table des plis AA0001 ou coefficient nul)");
            quantites[e] = q;
        }
        var e9 = CalculDev100.Agregat(quantites.Values);

        // 3. Lignes (SPPROP, CALO / CALM / CALS) et cumuls du pied
        var lignes = new Dictionary<LigneFabrication, ResultatLigne>();
        decimal matieres = 0, sousTraitance = 0, ateliers = 0, machine = 0, mainOeuvre = 0;
        // Lot S5d : cumuls mille plus (VM de SPPIED) et postes atelier + section du F17
        decimal matieresM = 0, sousTraitanceM = 0, ateliersM = 0, machineM = 0, mainOeuvreM = 0;
        var postesOperations = new Dictionary<string, PosteMarge>();
        var ordrePostes = new List<string>();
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
                    case LigneFabricationMatiere:
                        matieres += res.Valeur;
                        matieresM += res.ValeurMp;
                        break;
                    case LigneFabricationSousTraitance when res.Resultat > 0:
                        sousTraitance += res.Valeur;
                        sousTraitanceM += res.ValeurMp;
                        break;
                    case LigneFabricationOperation op:
                        ateliers += res.Valeur;
                        machine += CalculDev100.T(res.Resultat * tm, 2);
                        mainOeuvre += CalculDev100.T(res.Resultat * tmo, 2);
                        ateliersM += CalculDev100.T(res.ResultatMp * (tm + tmo), 2);
                        machineM += CalculDev100.T(res.ResultatMp * tm, 2);
                        mainOeuvreM += CalculDev100.T(res.ResultatMp * tmo, 2);
                        MargesPostes.Cumuler(postesOperations, ordrePostes, op.operationMachine?.section, tm + tmo, res.Resultat, res.ResultatMp);
                        break;
                }
            }
        }

        // 4. Papier (SPPIED)
        var papiers = new Dictionary<ElementDevis, PapierElement>();
        decimal papier = 0, papierFg = 0, poidsAchete = 0, r5 = 0, r6 = 0, papierM = 0, papierFgM = 0, poidsAcheteM = 0;
        foreach (var e in devis.Elements)
        {
            var p = CalculDev100.Papier(e, quantites[e], perteBobine);
            if (p is null) continue;
            papiers[e] = p;
            r5 += p.PoidsSansGache;            // R(5) : poids pour le port
            r6 += T(quantites[e].Ptfo, 3);     // R(6) (9,3) : poids format ouvert (méthode de poids 1)
            if (p.Compte) { papier += p.ValeurAchetee; papierM += p.ValeurMillePlus; }
            if (CalculDev100.BaseFraisGenerauxPapier(p.Provenance, devis.typeProduit)) { papierFg += p.ValeurAchetee; papierFgM += p.ValeurMillePlus; }
            poidsAchete += p.PoidsAchete;
            poidsAcheteM += p.PoidsMillePlus;
        }
        // Port des livraisons (SPCLAD), recalculé si le poids à transporter a changé ; sinon port enregistré
        ResultatPort? resultatPort = null;
        if (livraisons is not null)
        {
            resultatPort = CalculPort.Calculer(new EntreesPort(devis.enlevementAlivrer ?? "", devis.typePort ?? "",
                devis.transporteur?.Id ?? 0, devis.FractionLivraisons, devis.Quantite, poidsEnregistre, T(r5, 3), T(r6, 3),
                livraisons, livraisonsModifiees), referentiel.Port);
            port = resultatPort.Port;
            anomalies.AddRange(resultatPort.Anomalies);
        }
        decimal pra = port + papier + matieres + sousTraitance + ateliers;
        var portM = resultatPort?.PortMillePlus ?? 0;     // VM(29) = DPMP

        // 5. Pied (méthodes A et F ; B et C depuis le lot S5f)
        var par = referentiel.Parametre;
        ResultatPied? pied = taux is null ? null : CalculDev100.Pied(new EntreesPied(par.MethodeCoefficient?.Trim() ?? "", port, papier, papierFg,
            matieres, sousTraitance, machine, mainOeuvre, ateliers, poidsAchete,
            [par.TauxFGPapierOuMethodeB, par.TauxFGMainOeuvre, par.TauxFGMachine, par.TauxFGSousTraitance, par.TauxFGMatiere,
             par.TauxPVMini, par.TauxPVConseille, par.MajorationCR60, par.MajorationCR90, par.MajorationCR120],
            taux, devis.Quantite, devis.uniteVente?.DiviseurQuantite ?? 0,
            new EntreesMillePlus(portM, papierM, papierFgM, matieresM, sousTraitanceM, machineM, mainOeuvreM, ateliersM, poidsAcheteM),
            MethodesPied.Entrees(devis, referentiel)));
        if (pied is { MethodePortee: false }) anomalies.Add($"Méthode de calcul {par.MethodeCoefficient?.Trim()} : pied non porté (méthodes A, B, C et F)");

        // DEPOIP = E2PDSP de DEV100 (fin de FPIED) : poids à transporter R(5), ou R(6) majoré en méthode de poids 1
        decimal poidsPapier = T(resultatPort?.Poids ?? T(r5, 3), 2);
        return new ResultatCalculDevis(quantites, lignes, papiers, port, papier, matieres, sousTraitance, ateliers, pra, pied,
            moteur.Anomalies.Concat(anomalies).ToList(), poidsPapier, resultatPort,
            par is null ? null : MargesPostes.Postes(par, matieres, matieresM, papier, papierM, poidsAchete, sousTraitance, sousTraitanceM,
                port, portM, ordrePostes.Select(x => postesOperations[x])));
    }
}

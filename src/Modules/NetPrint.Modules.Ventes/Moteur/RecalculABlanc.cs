using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Recalcul « à blanc » d'un devis chargé (lots S2a, S2b) : on recalcule le devis tel qu'il est en base et on
// compare, ligne par ligne et au centime, avec ce que DEV100 a enregistré. Aucune écriture.
//
// Depuis S2b, les quantités et les lignes sont calculées par le port direct de DEV100 (CalculDev100 : CALNTR,
// SPPROP, CALO, CALM, CALS) et non plus par CalculeBases / CalculeResultat du modèle Devis2017 ; depuis S2c-1, le PRA
// aussi (papier SPPIED + port enregistré + valeurs des lignes, comme V(40)).
//
// Deux modes, pour localiser les écarts :
//   - Lignes  : boîtes enregistrées (nombre, temps, cadence, quantité, diviseur) et tours / métrage de l'élément
//               enregistrés (DDNTR, DDNTRM, DDNML) : contrôle de SPPROP et de CALO / CALM / CALS ;
//   - Complet : on refait aussi les réponses, les tableaux, les précalculs et la gâche automatique (TraiteElement),
//               et les quantités de l'élément (CALNTR) : contrôle du paramétrage et de CALNTR.
// La valeur d'une opération est calculée aux taux horaires enregistrés dans la ligne (DDPRMA + DDPRMO) et aussi aux
// taux actuels du paramétrage, pour séparer un écart de taux d'un écart de calcul.
// Comparaison à la précision de la base : résultat 3 décimales, valeur 2, tours et métrage entiers, poids 3.
// =====================================================================
public enum ModeRecalcul { Lignes, Complet }

public sealed record EcartLigne(
    int Element, int Ligne, string Type, string Reference, string Regle, bool Calculee,
    decimal ResultatDev100, decimal Resultat,
    decimal ValeurDev100, decimal Valeur, decimal ValeurTauxEnregistres,
    decimal BaseDev100, decimal Base,
    string BoitesDev100, string Boites)
{
    public decimal EcartResultat => Resultat - ResultatDev100;
    public decimal EcartValeur => Valeur - ValeurDev100;
    public decimal EcartValeurTauxEnregistres => ValeurTauxEnregistres - ValeurDev100;
    public bool EnEcart => !Calculee || EcartResultat != 0 || EcartValeurTauxEnregistres != 0;
}

// Quantités de l'élément : enregistrées par DEV100 / calculées par CALNTR
public sealed record EcartElement(
    int Element,
    decimal ToursDev100, decimal Tours,
    decimal ToursMillePlusDev100, decimal ToursMillePlus,
    decimal GacheFixeDev100, decimal GacheFixe,
    decimal MetrageDev100, decimal Metrage,
    decimal PoidsDev100, decimal Poids);

public sealed record EcartMontant(string Libelle, string Colonne, decimal Dev100, decimal Calcule, bool Indicatif = false)
{
    public decimal Ecart => Calcule - Dev100;
}

public sealed record RapportControle(
    int Numero, int Version, int Hypothese, string Designation, ModeRecalcul Mode, string Methode,
    IReadOnlyList<EcartLigne> Lignes, IReadOnlyList<EcartElement> Elements, IReadOnlyList<EcartMontant> Montants,
    IReadOnlyList<string> Anomalies, IReadOnlyList<string>? Details = null)
{
    public int LignesEnEcart => Lignes.Count(l => l.EnEcart);
    public decimal SommeEcartsValeur => Lignes.Sum(l => Math.Abs(l.EcartValeurTauxEnregistres));
}

public static class RecalculABlanc
{
    public static RapportControle Executer(DevisCharge charge, ReferentielDevis referentiel, ModeRecalcul mode)
    {
        var devis = charge.Devis;
        var moteur = new MoteurDevis(referentiel, charge.PerteBobine);
        var anomalies = new List<string>();
        var elements = MoteurDevis.TousLesElements(devis).ToList();

        // Complet : réponses, tableaux, précalculs et gâche automatique
        if (mode == ModeRecalcul.Complet)
        {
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
        }

        // Quantités des éléments (CALNTR) ; en mode Lignes, tours et métrage enregistrés par DEV100
        var quantites = new Dictionary<int, QuantitesElement>();
        var calculees = new Dictionary<int, QuantitesElement>();
        foreach (var e in devis.Elements)
        {
            var q = CalculDev100.Calntr(e, referentiel.GetPli);
            calculees[e.Id] = q;
            if (q.FormatOuvertNonCalcule) anomalies.Add($"Élément {e.Id} : format ouvert non saisi et non calculé par le type de pli « {(e.TypePli ?? "").Trim()} » / {e.Pages} pages (absent de la table des plis AA0001 ou coefficient nul)");
            var en = charge.Enregistre.Elements.FirstOrDefault(x => x.Element == e.Id);
            if (mode == ModeRecalcul.Lignes && en is not null)
            {
                var c = q.Copie();
                c.Ntr = en.Tours; c.Ntrm = en.ToursMillePlus; c.Nml = en.Metrage;
                // métrage avec gâche : celui de CALNTR si son métrage est celui de DEV100, sinon au prorata des tours
                if (q.Nml != en.Metrage) c.Nmla = c.Ntrh > 0 ? CalculDev100.T(en.Metrage * c.Ntr / c.Ntrh, 0) : c.Nmla;
                quantites[e.Id] = c;
            }
            else quantites[e.Id] = q;
        }
        var e9 = CalculDev100.Agregat(quantites.Values);

        // Lignes : calcul DEV100 et rapprochement par élément et n° de ligne D60002
        var enregistrees = charge.Enregistre.Lignes.GroupBy(x => (x.Element, x.Ligne)).ToDictionary(g => g.Key, g => g.First());
        var resultats = new Dictionary<(int, int), (LigneFabrication Ligne, ResultatLigne Res)>();
        foreach (var e in elements)
        {
            var q = quantites.TryGetValue(e.Id, out var qe) ? qe : QuantitesElement.Vide;
            foreach (var l in MoteurDevis.Lignes(e))
            {
                if (l.regle is null || (MoteurDevis.ReferenceManquante(l) && l is not LigneFabricationSousTraitance)) continue;   // sous-traitance non codée : calculée
                enregistrees.TryGetValue((e.Id, l.NumeroLigne), out var en);
                var taux = en is null ? TauxActuels(l) : en.TauxMachine + en.TauxMainOeuvre;
                try
                {
                    var res = CalculDev100.Calculer(l, e, q, e9, taux);
                    l.BaseCalcul = res.Base;
                    l.BaseCalculMP = res.BaseMp;
                    l.Resultat = res.Resultat;
                    l.ResultatMP = res.ResultatMp;
                    resultats[(e.Id, l.NumeroLigne)] = (l, res);
                }
                catch (DivideByZeroException)
                {
                    anomalies.Add($"Élément {e.Id} : division par zéro dans le calcul de la ligne {l.NumeroLigne}");
                }
            }
        }
        moteur.ValoriseDevis(devis);   // pied Devis2017 : ne sert plus qu'aux méthodes B et C, non encore portées

        var lignes = new List<EcartLigne>();
        decimal valeurLignes = 0, valeurLignesDev100 = 0, matieres = 0, sousTraitance = 0, ateliers = 0, machine = 0, mainOeuvre = 0;
        foreach (var en in charge.Enregistre.Lignes)
        {
            bool calculee = resultats.TryGetValue((en.Element, en.Ligne), out var x);
            var l = calculee ? x.Ligne : null;
            decimal valeur = calculee ? x.Res.Valeur : 0;
            decimal valeurActuelle = calculee
                ? (l is LigneFabricationOperation ? CalculDev100.T(x.Res.Resultat * TauxActuels(l), 2) : valeur)
                : 0;
            // V(5), V(6), V(9) à V(18) de DEV100 : une sous-traitance n'est comptée que si son résultat est positif
            if (!(l is LigneFabricationSousTraitance && x.Res.Resultat <= 0)) valeurLignes += valeur;
            // Valeurs enregistrées par DEV100, même règle (sous-traitance de résultat positif) : pour en déduire son papier
            if (!(en.Type.Trim() == "S" && en.Resultat <= 0)) valeurLignesDev100 += en.Valeur;
            switch (l)
            {
                case LigneFabricationMatiere: matieres += valeur; break;
                case LigneFabricationSousTraitance when x.Res.Resultat > 0: sousTraitance += valeur; break;
                case LigneFabricationOperation:
                    ateliers += valeur;
                    machine += CalculDev100.T(x.Res.Resultat * en.TauxMachine, 2);          // V(7)
                    mainOeuvre += CalculDev100.T(x.Res.Resultat * en.TauxMainOeuvre, 2);    // V(8)
                    break;
            }
            lignes.Add(new EcartLigne(en.Element, en.Ligne, en.Type.Trim(), en.Reference.Trim(), l?.regle?.Id?.Trim() ?? "", calculee,
                en.Resultat, calculee ? x.Res.Resultat : 0, en.Valeur, valeurActuelle, valeur,
                en.Base, calculee ? x.Res.Base : 0,
                Boites(en.Nombre, en.Temps, en.Cadence, en.Quantite, en.Diviseur),
                l is null ? "" : Boites(l.Nombre, l.TempsUnitaire, l.Cadence, l.Quantite, l.Diviseur)));
        }

        // Éléments : quantités enregistrées par DEV100 et calculées par CALNTR
        var elts = new List<EcartElement>();
        foreach (var en in charge.Enregistre.Elements)
        {
            if (!calculees.TryGetValue(en.Element, out var q)) continue;
            elts.Add(new EcartElement(en.Element, en.Tours, q.Ntr, en.ToursMillePlus, q.Ntrm, en.ToursGacheFixe, q.Ntrg,
                en.Metrage, q.Nml, en.PoidsPapier, q.Pdsp));
        }

        // Pied du devis
        var v = charge.Enregistre;
        // Papier (V(4)) : port direct de SPPIED, élément par élément
        decimal papier = 0, papierFg = 0, poidsAchete = 0;
        var details = new List<string>();
        foreach (var e in devis.Elements)
        {
            var p = CalculDev100.Papier(e, quantites[e.Id], charge.PerteBobine);
            if (p is null) continue;
            if (p.Compte) papier += p.ValeurAchetee;
            if (CalculDev100.BaseFraisGenerauxPapier(p.Provenance, devis.typeProduit)) papierFg += p.ValeurAchetee;   // V(3) : base des frais généraux papier
            poidsAchete += p.PoidsAchete;                                          // R(4) : base de la manutention
            details.Add(FormattableString.Invariant(
                $"papier élément {e.Id} : {e.FeuilleOuBobine?.Trim()} cond. {e.support?.ConditionnePar} unité {e.support?.UniteAchat?.Trim()} prix {e.support?.PrixAchat} provenance {p.Provenance} stocké {e.PapierStocke} ; poids sans gâche {p.PoidsSansGache} avec gâche {p.PoidsAvecGache} acheté {p.PoidsAchete} ; valeur utilisée {p.ValeurUtilisee} achetée {p.ValeurAchetee}"));
        }
        decimal pra = v.Port + papier + valeurLignes;

        // Pied (méthodes A et F de DEV100), avec les taux enregistrés dans D5000F
        var par = referentiel.Parametre;
        ResultatPied? pied = v.Taux is null ? null : CalculDev100.Pied(new EntreesPied(par.MethodeCoefficient?.Trim() ?? "", v.Port, papier, papierFg,
            matieres, sousTraitance, machine, mainOeuvre, ateliers, poidsAchete,
            [par.TauxFGPapierOuMethodeB, par.TauxFGMainOeuvre, par.TauxFGMachine, par.TauxFGSousTraitance, par.TauxFGMatiere,
             par.TauxPVMini, par.TauxPVConseille, par.MajorationCR60, par.MajorationCR90, par.MajorationCR120],
            v.Taux, devis.Quantite, devis.uniteVente?.DiviseurQuantite ?? 0, Methodes: MethodesPied.Entrees(devis, referentiel)));
        bool porte = pied?.MethodePortee == true;
        details.Add(FormattableString.Invariant(
            $"pied : méthode {par.MethodeCoefficient?.Trim()} ; quantité {devis.Quantite} ; unité de vente {devis.uniteVente?.Id} (diviseur {devis.uniteVente?.DiviseurQuantite}) ; marges TFM(6) {par.TauxPVMini} TFM(7) {par.TauxPVConseille} ; FG papier TFM(1) {par.TauxFGPapierOuMethodeB} ; taux enregistrés {v.Taux}"));
        decimal P(Func<ResultatPied, decimal> f, decimal devis2017) => porte ? f(pied!) : devis2017;
        decimal poidsQuantite = CalculDev100.T(quantites.Values.Where(q => !q.SansPapier).Sum(q => q.Ntr * q.Pdfp), 2);
        var montants = new List<EcartMontant>
        {
            new("PRA = port + papier + matières + sous-traitance + ateliers", "DEPRA", v.Pra, pra),
            new("   dont port (D50001, enregistré)", "V(29)", v.Port, v.Port, true),
            // DEV100 : PRA − port − valeurs des lignes enregistrées (avec les valeurs recalculées, un écart de ligne passait pour un
            // écart de papier)
            new("   dont papier (SPPIED ; DEV100 déduit du PRA)", "V(4)", v.Pra - v.Port - valeurLignesDev100, papier, true),
            new("Poids papier (tours × poids de la feuille)", "DEPOIP", v.PoidsPapier, poidsQuantite),
            new("Frais de manutention (poids acheté × taux)", "DEMFMA", v.FraisManutention, P(x => x.FraisManutention, devis.MontantFraisManutention), !porte),
            new("Frais administratifs", "DEMFA", v.FraisAdministratifs, P(x => x.FraisAdministratifs, 0), !porte),
            new("Frais généraux (avec manutention et frais administratifs)", "DEMFG", v.FraisGeneraux, P(x => x.FraisGeneraux, devis.MontantFraisGeneraux), !porte),
            new("Frais commerciaux (commission et honoraires)", "DEMCO", v.Commission, P(x => x.FraisCommerciaux, devis.MontantFraisCommerciaux), !porte),
            new("Escompte", "DEMES", v.Escompte, P(x => x.Escompte, devis.MontantFraisEscompte), !porte),
            new("Ristourne", "DEMRI", v.Ristourne, P(x => x.Ristourne, devis.MontantFraisRistourne), !porte),
            new("Majoration conditions de règlement", "DEMCR", v.MajorationReglement, P(x => x.MajorationReglement, devis.MontantFraisCR), !porte),
            new("Frais financiers", "DEMFF", v.FraisFinanciers, P(x => x.FraisFinanciers, devis.MontantFraisFinanciers), !porte),
            new("Frais de stockage", "DEMFS", v.FraisStockage, P(x => x.FraisStockage, devis.MontantFraisStockage), !porte),
            new("Prix de revient", "DEPR", v.PrixRevient, P(x => x.PrixRevient, Math.Round(devis.MontantTotalPRMethodeB, 2, MidpointRounding.AwayFromZero)), !porte),
            new("PV mini par unité de vente", "DEPVM", v.PvMini, P(x => x.PvMiniUv, Math.Round(devis.PVMini, 2, MidpointRounding.AwayFromZero)), !porte),
            new("PV conseillé par unité de vente", "DEPVC", v.PvConseille, P(x => x.PvConseilleUv, Math.Round(devis.PVConseille, 2, MidpointRounding.AwayFromZero)), !porte),
        };
        // Méthodes B et C (lot S5f) : la commission est recalculée par le pied (table ratio PV / prix de revient, F500F),
        // DEV100 l'enregistre dans DETCO
        if (porte && pied!.Detail is { } dm && v.Taux is { } tx)
            montants.Add(new("Taux de commission recalculé (méthodes B / C)", "DETCO", tx.Commission, dm.TauxCommission));

        return new RapportControle(devis.Id, devis.Version, devis.Hypothese, (devis.Designation ?? "").Trim(), mode,
            referentiel.Parametre.MethodeCoefficient ?? "", lignes, elts, montants,
            charge.Anomalies.Concat(moteur.Anomalies).Concat(anomalies).ToList(), details);
    }

    private static decimal TauxActuels(LigneFabrication l) =>
        l is LigneFabricationOperation { operationMachine: { } op } ? op.TauxHoraireMachine + op.TauxHoraireMO : 0;

    private static string Boites(decimal n, decimal t, decimal c, decimal q, decimal d) =>
        FormattableString.Invariant($"N {n:0.###} T {t:0.###} C {c:0.###} Q {q:0.###} D {d:0.###}");

}

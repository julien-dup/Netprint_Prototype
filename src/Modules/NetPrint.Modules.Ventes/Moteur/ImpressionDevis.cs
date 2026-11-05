using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Impression d'un élément (lot S3c-4), d'après DEV100 : écarts du lot S3c-1.
//
//   - SPMODR : détection de ce qu'il faut refaire quand une donnée de l'élément change (IMPIMP) :
//       'C' (reconstitution de l'impression) : couleurs recto / verso / basculées, plaques ou couleurs différentes ;
//       'R' (recalcul de la cadence) : grammage, épaisseur, nature du support, poses, pages, quantité de l'élément ou
//       du devis, éléments identiques, gâche variable (élément ou devis), formats fini et de tirage ;
//   - CALCAD : cadence d'une ligne de roulage (RO, RM, RP) = cadence du détail C50021 (sinon cadence standard de
//     l'opération SOCAST), abattue selon le grammage et le nombre de tours (MTGR / MTQT, 25 postes MTPC de AA000J) ;
//     tours = tours sans gâche si SOGACH = 'O', sinon tours avec gâche ;
//   - SPDFAB : réductions des rubriques liées (P perte en tours, R % en cumul, S % limite, L limite en tours) ;
//   - SPMACH : contrôle des formats de la machine (420, 421, 41) et du nombre de passages (44).
// Écarts connus : formats en pouces non convertis ; le format de tirage n'est pas recalculé (format maxi pour une
// feuille sans format, développement pour une roto fixe : seulement pour le contrôle).
// =====================================================================
public static class ImpressionDevis
{
    private static decimal T(decimal v, int d) => CalculDev100.T(v, d);

    // ---------- SPMODR ----------
    public static bool CouleursDifferentes(int[] avant, int[] apres) => !avant.SequenceEqual(apres);

    public static int[] Couleurs(ElementDevis e) =>
        [e.CouleursRecto, e.CouleursVerso, e.CouleursBascule, e.PlaquesDifferentes, e.CouleursDifferentes];

    // Données lues par le recalcul de cadence (IMPIMP = 'R' de SPMODR), hors en-tête du devis
    public static (int, int, int, int, decimal, int, decimal, string, string, decimal, decimal, decimal, decimal, decimal) CleCadence(ElementDevis e) =>
        (e.Quantite, e.ElementsIdentiques, e.Poses, e.Pages, e.GacheVariable, e.support?.grammage ?? 0,
         e.support?.epaisseur?.Longueur ?? 0, (e.Sorte ?? "").Trim(), (e.FraisFixesMultiplies ?? "").Trim(),
         e.formatFini?.Largeur ?? 0, e.formatFini?.Hauteur ?? 0, e.formatFini?.Cote3 ?? 0,
         e.formatTirage?.Largeur ?? 0, e.formatTirage?.Hauteur ?? 0);

    // ---------- CALCAD ----------
    // Cadence abattue (0 = pas d'abattement : grammage ou tours hors du tableau de la machine)
    public static decimal Calcad(MachineImpression m, int grammage, decimal tours, decimal cadence)
    {
        var g = m.grammages; var qt = m.quantites; var pc = m.abattements;
        if (g is not { Length: >= 6 } || qt is not { Length: >= 6 } || pc is not { Length: >= 25 }) return 0;
        if (grammage < g[0] || grammage > g[5] || tours < qt[0] || tours > qt[5]) return 0;
        // Boucles DO 2 à 6 de DEV100 : sans sortie anticipée l'indice vaut 7 (tel quel, poste plafonné à 25)
        int x = 7, y = 7;
        for (var k = 2; k <= 6; k++) if (grammage < g[k - 1]) { x = k - 1; break; }
        for (var k = 2; k <= 6; k++) if (tours < qt[k - 1]) { y = k - 1; break; }
        var poste = Math.Min(25, (y - 1) * 5 + x);
        var z15 = T(T(cadence * pc[poste - 1], 0) / 100, 0);
        if (z15 > 999999) return 999999;
        return z15 > 1 ? z15 : 0;
    }

    // Réductions de cadence des rubriques (SPDFAB : E4CAD, E4PCC, E4PCL, CADMAX)
    public sealed record Reductions(decimal Perte, decimal PourcentCumul, decimal PourcentLimite, decimal Maxi);

    public static Reductions ReductionsDe(ElementDevis e)
    {
        decimal perte = 0, cumul = 100, limite = 0, maxi = 999999;
        foreach (var r in e.EtapesProcess.SelectMany(x => x.RubriquesChoisies).Where(x => x.ReductionCadence != 0))
        {
            decimal lccad = r.ReductionCadence;
            switch ((r.typeReductionCadence ?? "").Trim())
            {
                case "P": perte -= lccad; break;
                case "R": cumul = T(T(cumul * (100 - lccad), 2) / 100, 2); break;
                case "S": if (lccad > limite) limite = lccad; break;
                case "L": if (lccad < maxi) maxi = lccad; break;
            }
        }
        return new Reductions(perte, cumul, limite, maxi);
    }

    // Cadence d'une ligne de roulage : CALCAD puis réductions (la plus petite des 3, au moins 1)
    public static decimal CadenceRoulage(ElementDevis e, LigneFabricationOperation l, QuantitesElement q, Reductions red)
    {
        decimal licad = l.modele?.Cadence ?? 0;
        if (licad == 0) licad = l.operationMachine?.CadenceStandard ?? 0;
        if (e.machineImpression is { } m)
        {
            var tours = l.operationMachine?.CadenceSurToursNets == true ? q.Ntrh : q.Ntr;
            var cadc = Calcad(m, e.support?.grammage ?? 0, tours, licad);
            if (cadc != 0) licad = cadc;
        }
        var wcad1 = T(T(licad * red.PourcentCumul, 2) / 100, 2) + red.Perte;
        var wcad2 = T(T((100 - red.PourcentLimite) * licad, 2) / 100, 2);
        licad = T(Math.Min(Math.Min(wcad1, wcad2), red.Maxi), 0);
        return licad <= 0 ? 1 : licad;
    }

    // ---------- SPMACH : formats et passages ----------
    // null si la machine convient à l'élément, sinon le message (bloquant)
    public static string? ControlerFormats(ElementDevis e, MachineImpression? m)
    {
        if (m is null) return null;
        decimal tml = 0, tmh = 0;
        decimal lrfp = e.support?.Format?.Largeur ?? 0, hafp = e.support?.Format?.Hauteur ?? 0;
        decimal lrft = e.formatTirage?.Largeur ?? 0, haft = e.formatTirage?.Hauteur ?? 0;
        if (lrft != 0) { tml = lrft; tmh = haft; }
        else if (lrfp != 0) { tml = lrfp; tmh = hafp; }
        decimal lrmi = m.FormatMiniSupport?.Largeur ?? 0, hami = m.FormatMiniSupport?.Hauteur ?? 0;
        decimal lrmx = m.FormatMaxiSupport?.Largeur ?? 0, hamx = m.FormatMaxiSupport?.Hauteur ?? 0;
        var tirage = $"{tml:0.##} × {tmh:0.##}";
        switch (m.Type)
        {
            case TypeMachineImpression.plat:
                if (tml == 0) tml = m.FormatMaxiImpression?.Largeur ?? 0;
                if (tmh == 0) tmh = m.FormatMaxiImpression?.Hauteur ?? 0;
                tirage = $"{tml:0.##} × {tmh:0.##}";
                if (lrmi == 0 || hami == 0 || lrmx == 0 || hamx == 0)
                    return $"Formats mini / maxi de la machine {m.Id.Trim()} non renseignés (420)";
                var hors = false;
                if (tml > lrmx && (tml > hamx || tmh > lrmx)) hors = true;
                if (tmh > hamx && (tmh > lrmx || tml > hamx)) hors = true;
                if (hors)
                {
                    // Papier donné sans format de tirage : DEV100 prend le format maxi de la machine
                    if (lrfp != 0 && lrft == 0) { tmh = hamx; tml = lrmx; }
                    else return $"Format de tirage {tirage} supérieur au format maxi de la machine {m.Id.Trim()} ({lrmx:0.##} × {hamx:0.##}) (421)";
                }
                if ((tml <= lrmx && tmh > hamx && tml <= hamx && tmh > lrmx) || (tml > lrmx && tmh > hamx && tml > hamx && tmh > lrmx))
                    return $"Format de tirage {tirage} supérieur au format maxi de la machine {m.Id.Trim()} ({lrmx:0.##} × {hamx:0.##}) (421)";
                if ((tml < lrmi && tml < hami) || (tmh < lrmi && tmh < hami) || (tml < lrmi && tmh < lrmi) || (tml < hami && tmh < hami))
                    return $"Format de tirage {tirage} inférieur au format mini de la machine {m.Id.Trim()} ({lrmi:0.##} × {hami:0.##}) (421)";
                break;
            case TypeMachineImpression.rotoFixe:
                if (tml == 0) tml = m.FormatMaxiImpression?.Largeur ?? 0;
                if (tml > lrmx)
                    return $"Largeur de tirage {tml:0.##} supérieure à la largeur maxi de la machine {m.Id.Trim()} ({lrmx:0.##}) (421)";
                if (tmh != 0 && m.Developpement != 0 && tmh != m.Developpement)
                    return $"Hauteur de tirage {tmh:0.##} différente du développement de la machine {m.Id.Trim()} ({m.Developpement}) (41)";
                break;
            case TypeMachineImpression.rotoVariable:
                if (tml > lrmx)
                    return $"Largeur de tirage {tml:0.##} supérieure à la largeur maxi de la machine {m.Id.Trim()} ({lrmx:0.##}) (421)";
                break;
        }
        if (!m.PlusieursPassages && !m.RectoVersoEnUnPassage && e.CouleursVerso != 0)
            return $"La machine {m.Id.Trim()} n'imprime pas le verso (un seul passage, pas de retiration) (44)";
        return null;
    }
}

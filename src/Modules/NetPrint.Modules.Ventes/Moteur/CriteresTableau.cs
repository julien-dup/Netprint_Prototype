using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Critères des tableaux de calcul (abscisse / ordonnée), lot S2a.
// Port de Devis2017 RechercheTableau : mêmes codes et mêmes valeurs, appelés par un aiguillage au lieu de la
// réflexion (un code inconnu renvoie null et est noté en anomalie, Devis2017 plantait).
// CORRECTIONS (port WinDev, d'après SPRCHR de DEV100) : NF, CA et UC ajoutés ; E1 à E3 reprennent les conversions
// d'épaisseur des précalculs EP1 à EP3. Revue du 09/11 (TABMAC) : TR = E4NTR (tours avec la gâche variable, CALNTR),
// FE = E4NTR / E4NBFT arrondi, ML = E4NML (métrage sans gâche, CALNTR) ; Devis2017 prenait les tours sans gâche.
// Hauteurs en mm entiers (HAUM 4,0 ; poucetomm pour un devis en pouces) pour HF, AB, HT, SF et ST, comme TABMAC ;
// format fini de l'élément s'il a une hauteur, sinon celui du devis (E4HAFF / E1HAFF) ; surfaces en cm² au centième.
// =====================================================================
public static class CriteresTableau
{
    public static decimal? Valeur(string? code, ElementDevis e, RubriqueChoisie? rub, decimal perteBobine)
    {
        var d = e.devis;
        return (code ?? "").Trim() switch
        {
            "GR" => e.support?.grammage ?? 0,
            "E1" => Precalculs.Calculer("EP1", e, rub, perteBobine),
            "E2" => Precalculs.Calculer("EP2", e, rub, perteBobine),
            "E3" => Precalculs.Calculer("EP3", e, rub, perteBobine),
            "NS" => e.support?.sousSorte?.natureSupport ?? 0,
            "LF" => e.GetFormatFini().Largeur,
            "HF" => HauteurMm(e, Fini(e).Hauteur),
            "AB" => Fini(e).Largeur + HauteurMm(e, Fini(e).Hauteur),
            "H" => e.GetFormatFini().Cote3,
            "LT" => e.formatTirage.Largeur,
            "HT" => HauteurMm(e, e.formatTirage.Hauteur),
            "SF" => SurfaceCm2(Fini(e).Largeur, HauteurMm(e, Fini(e).Hauteur)),
            "ST" => SurfaceCm2(e.formatTirage.Largeur, HauteurMm(e, e.formatTirage.Hauteur)),
            "TR" => CalculDev100.Calntr(e).Ntr,
            "ML" => CalculDev100.Calntr(e).Nml,
            "PG" => e.Pages,
            "ID" => e.ElementsIdentiques,
            "QE" => e.GetQuantite(),
            "FE" => Feuilles(CalculDev100.Calntr(e).Ntr, e.NbFeuilles),
            "CR" => e.CouleursRecto,
            "CV" => e.CouleursVerso,
            "CB" => e.CouleursBascule,
            "NP" => e.Poses,
            "R1" => rub?.Reponses[0] ?? 0,
            "R2" => rub?.Reponses[1] ?? 0,
            "R3" => rub?.Reponses[2] ?? 0,
            "R4" => rub?.Reponses[3] ?? 0,
            "R5" => rub?.Reponses[4] ?? 0,
            // AJOUTS (SPRCHR de DEV100, repris du port WinDev)
            "NF" => (d?.NombreCahiers ?? 0) + (d?.NombreCarbones ?? 0),
            "CA" => d?.NbCahierAssembler ?? 0,
            "UC" => d is null || d.EmballagePar == 0 ? 0 : (decimal)d.Quantite / d.EmballagePar,
            _ => null,
        };
    }

    private static decimal HauteurMm(ElementDevis e, decimal hauteur) => PoucesDevis.HauteurMm(hauteur, e.devis?.CodeHauteur);

    // Format fini : celui de l'élément s'il a une hauteur (E4HAFF <> 0), sinon celui du devis (E1LRFF, E1HAFF)
    private static (decimal Largeur, decimal Hauteur) Fini(ElementDevis e) =>
        e.formatFini is { Hauteur: not 0 } f ? (f.Largeur, f.Hauteur) : (e.devis?.formatFini?.Largeur ?? 0, e.devis?.formatFini?.Hauteur ?? 0);

    // largeur MULT hauteur dans ABCORD (10,2, tronqué), puis DIV(H) 100 : cm² au centième
    private static decimal SurfaceCm2(decimal largeur, decimal hauteurMm) =>
        decimal.Round(decimal.Round(largeur * hauteurMm, 2, MidpointRounding.ToZero) / 100, 2, MidpointRounding.AwayFromZero);

    // E4NTR DIV(H) E4NBFT dans ABCORD (10,2) : feuilles de papier (refente), au centième
    private static decimal Feuilles(decimal tours, decimal nombreFeuilles) =>
        nombreFeuilles > 0 ? decimal.Round(tours / nombreFeuilles, 2, MidpointRounding.AwayFromZero) : tours;
}

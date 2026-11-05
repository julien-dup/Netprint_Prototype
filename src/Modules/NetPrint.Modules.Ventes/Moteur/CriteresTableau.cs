using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Critères des tableaux de calcul (abscisse / ordonnée), lot S2a.
// Port de Devis2017 RechercheTableau : mêmes codes et mêmes valeurs, appelés par un aiguillage au lieu de la
// réflexion (un code inconnu renvoie null et est noté en anomalie, Devis2017 plantait).
// CORRECTIONS (port WinDev, d'après SPRCHR de DEV100) : NF, CA et UC ajoutés ; E1 à E3 reprennent les conversions
// d'épaisseur des précalculs EP1 à EP3.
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
            "HF" => e.GetFormatFini().GetHauteurMM(),
            "AB" => e.GetFormatFini().Largeur + e.GetFormatFini().GetHauteurMM(),
            "H" => e.GetFormatFini().Cote3,
            "LT" => e.formatTirage.Largeur,
            "HT" => e.formatTirage.GetHauteurMM(),
            "SF" => e.GetFormatFini().GetSurfaceM2() * 10000.0M,
            "ST" => e.formatTirage.GetSurfaceM2() * 10000.0M,
            "TR" => e.ToursUtiles,
            "ML" => e.MetrageUtile,
            "PG" => e.Pages,
            "ID" => e.ElementsIdentiques,
            "QE" => e.GetQuantite(),
            "FE" => e.FeuillesUtiles,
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
}

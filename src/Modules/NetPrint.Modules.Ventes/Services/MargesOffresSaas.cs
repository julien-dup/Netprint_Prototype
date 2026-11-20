using System.Globalization;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Noyau.Parametres;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Marges d'impression des offres (recette du 20/11) : reprise du menu « Fichier > Marges » d'Offre.exe, fenêtre
// « Marges (millimètres) », qui les rangeait dans Offre.ini ([GENERAL] Gauche / Droite / Haut / Bas) et les appliquait
// par iMarge avant l'impression. Elles sont maintenant des paramètres de la société : SAASPARDEF / SAASPARVAL, domaine
// OFFRE (db/db2/20261120-1500_SAASPARDEF_marges_offre.sql). Valeur en mm, point décimal ; vide ou illisible : 0.
// =====================================================================
internal static class MargesOffresSaas
{
    internal const string Domaine = "OFFRE";
    internal const string Gauche = "MARGEGAUCHE", Droite = "MARGEDROITE", Haut = "MARGEHAUT", Bas = "MARGEBAS";

    // Au-delà, la page n'a plus de place pour le texte (une feuille A4 fait 210 mm de large)
    internal const decimal Maximum = 100m;

    public static async Task<MargesImpressionOffre> LireAsync(IParametresSaas parametres, CancellationToken ct)
    {
        async Task<decimal> Mm(string cle) =>
            decimal.TryParse((await parametres.LireAsync(Domaine, cle, ct))?.Replace(',', '.'), NumberStyles.Number,
                CultureInfo.InvariantCulture, out var v) && v > 0 ? v : 0m;
        return new MargesImpressionOffre(await Mm(Gauche), await Mm(Droite), await Mm(Haut), await Mm(Bas));
    }

    public static async Task EcrireAsync(IParametresSaas parametres, MargesImpressionOffre m, CancellationToken ct)
    {
        await parametres.EcrireAsync(Domaine, Gauche, Texte(m.Gauche), ct);
        await parametres.EcrireAsync(Domaine, Droite, Texte(m.Droite), ct);
        await parametres.EcrireAsync(Domaine, Haut, Texte(m.Haut), ct);
        await parametres.EcrireAsync(Domaine, Bas, Texte(m.Bas), ct);
    }

    internal static string Texte(decimal mm) => mm.ToString("0.##", CultureInfo.InvariantCulture);
}

using NetPrint.Socle.Incidents;

namespace NetPrint.Modules.Ventes.Services;

// Journal des incidents : les anomalies du référentiel de calcul des devis de la société (opération, matière ou
// sous-traitance introuvable, chargement incomplet), notées au chargement et jusqu'ici invisibles.
// Seulement si le référentiel est déjà en mémoire : un incident ne déclenche jamais de lecture DB2.
internal sealed class AnomaliesReferentielDevis(ReferentielsDevis referentiels) : ISourceAnomalies
{
    private const int Max = 20;

    public IReadOnlyList<string> Lire(int societe)
    {
        if (referentiels.SiCharge(societe) is not { } r) return [];
        var toutes = r.Anomalies.ToList();
        if (toutes.Count == 0) return [];
        var dernieres = toutes.TakeLast(Max).Select(a => $"Référentiel des devis : {a}").ToList();
        if (toutes.Count > Max) dernieres.Insert(0, $"Référentiel des devis : {toutes.Count} anomalies, les {Max} dernières :");
        return dernieres;
    }
}

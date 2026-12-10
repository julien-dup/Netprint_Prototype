namespace NetPrint.Modules.Atelier.Services;

// =====================================================================
// Mouvements d'unités communs aux versions (lot T3 de PPG, remontés au socle au lot SA3) : règles sans base.
// controleStatutsSSCC est le même dans GRAPPG et ArticlesController. Testées par NetPrint.Modules.Atelier.Tests.
// =====================================================================
public static class ReglesMouvementsCommuns
{
    // Statuts permis par les écritures de rangement et de transfert (controleStatutsSSCC du PHP) : fabriquée, en stock, en
    // prépa, conditionnée
    public static readonly IReadOnlyList<string> StatutsDeplacables = ["1", "2", "3", "4"];

    // Refus d'écriture d'une unité dont le statut ne permet pas l'opération (message de controleStatutsSSCC) ; null sinon
    public static string? RefusStatut(string sscc, string statut) =>
        StatutsDeplacables.Contains(statut) ? null : $"Unité {sscc} {LibelleStatut(statut)} : opération impossible.";

    public static string LibelleStatut(string statut) => statut switch
    {
        "0" => "déclarée",
        "1" => "fabriquée",
        "2" => "en stock",
        "3" => "en prépa",
        "4" => "conditionnée",
        "5" => "expédiée",
        "6" => "sortie ou détruite",
        "7" => "retournée",
        _ => $"statut {statut}",
    };
}

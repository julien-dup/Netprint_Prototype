namespace NetPrint.Modules.Ventes.Contrats;

// Adresses des fiches du module Ventes (relatives, sans « / » de tête), pour les liens des autres modules
public static class UrlsVentes
{
    // Une clé à blanc donne /ventes/commandes/n° (la clé est facultative dans la route)
    public static string Commande(int numero, string? cle) =>
        string.IsNullOrWhiteSpace(cle) ? $"ventes/commandes/{numero}" : $"ventes/commandes/{numero}/{Uri.EscapeDataString(cle.Trim())}";

    // Type de coût : T devis type, C devis client
    public static string Devis(int numero, int version, int hypothese, string typeCout) =>
        $"ventes/devis/{numero}/{version}/{hypothese}/{Uri.EscapeDataString(typeCout)}";
}

namespace NetPrint.Modules.Ventes.Ecrans.Clients;

// Mise en forme commune aux fiches client et prospect
internal static class AffichageTiers
{
    public static string Date(DateOnly? d) => d is { } x ? x.ToString("dd/MM/yyyy") : "";

    // Chaque mot du filtre dans l'une des zones, sans tenir compte de la casse
    public static bool Contient(string filtre, params string[] zones) =>
        filtre.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(mot => zones.Any(z => z.Contains(mot, StringComparison.CurrentCultureIgnoreCase)));
}

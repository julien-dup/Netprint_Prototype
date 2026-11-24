namespace NetPrint.Web.Commun;

// Liste longue capable de rendre toutes ses lignes le temps d'un export Excel (LignesGrille)
public interface ILignesExportables
{
    // Rend toutes les lignes ; la tâche se termine quand elles sont dans la page
    Task ToutAfficherAsync();
    // Revient à l'affichage virtualisé (seules les lignes visibles)
    Task RevenirAsync();
}

// =====================================================================
// Export Excel des grilles (décision du 24/11/2026) : registre, par circuit, des listes longues de l'écran. Chaque
// LignesGrille s'y inscrit sous l'identifiant posé dans sa table (attribut data-export-grille) ; export.js le renvoie au
// moment d'exporter, ZoneExportExcel demande alors de tout afficher, puis de revenir à la normale.
// Un identifiant nul ou inconnu (grille ordinaire, liste déjà fermée) ne fait rien.
// =====================================================================
public sealed class ExportGrilles
{
    private readonly Dictionary<string, ILignesExportables> listes = [];

    public void Inscrire(string id, ILignesExportables liste) => listes[id] = liste;

    public void Desinscrire(string id) => listes.Remove(id);

    public Task PreparerAsync(string? id) => Trouver(id)?.ToutAfficherAsync() ?? Task.CompletedTask;

    public Task TerminerAsync(string? id) => Trouver(id)?.RevenirAsync() ?? Task.CompletedTask;

    private ILignesExportables? Trouver(string? id) =>
        id is not null && listes.TryGetValue(id, out var liste) ? liste : null;
}

namespace NetPrint.Socle.Incidents;

// =====================================================================
// Les dernières actions de l'utilisateur dans sa session (un par circuit Blazor : service « scoped ») :
// écrans ouverts (notés par la mise en page) ; les clics, eux, sont gardés dans le navigateur (saisie.js,
// netprintActions) et relus seulement au moment d'un incident. Jamais le contenu des zones saisies.
// =====================================================================
public sealed class FilActions
{
    private const int Max = 15;
    private const int LongueurMax = 120;
    private readonly Queue<ActionUtilisateur> _actions = new();

    // Écran affiché (nom du module courant, ex. « Devis »), renseigné par la mise en page
    public string Ecran { get; set; } = "";

    public void Noter(string texte) => Noter(DateTimeOffset.Now, texte);

    public void Noter(DateTimeOffset le, string texte)
    {
        texte = texte.Trim();
        if (texte.Length == 0) return;
        if (texte.Length > LongueurMax) texte = texte[..LongueurMax] + "…";
        lock (_actions)
        {
            _actions.Enqueue(new ActionUtilisateur(le, texte));
            while (_actions.Count > Max) _actions.Dequeue();
        }
    }

    public List<ActionUtilisateur> Lire()
    {
        lock (_actions) return [.. _actions];
    }

    // Écrans ouverts (serveur) et clics (navigateur) mêlés par heure ; les 15 plus récents
    public static List<ActionUtilisateur> Fusionner(IEnumerable<ActionUtilisateur> a, IEnumerable<ActionUtilisateur> b) =>
        [.. a.Concat(b).OrderBy(x => x.Le).TakeLast(Max)];
}

// Ce qu'un module sait déjà d'anormal pour une société (références introuvables, chargement incomplet…),
// joint à chaque incident de cette société. Ne doit rien charger ni interroger la base : on lit ce qui est en mémoire.
public interface ISourceAnomalies
{
    IReadOnlyList<string> Lire(int societe);
}

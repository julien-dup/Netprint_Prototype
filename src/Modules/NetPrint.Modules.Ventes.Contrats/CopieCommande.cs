namespace NetPrint.Modules.Ventes.Contrats;

// =====================================================================
// Copie d'une commande : option 3 de DOS500S, COPT 03 de DOS505 (SPCOP). Nouvelle commande pour le même client, en-tête
// proposé comme une création (valeurs du client) puis complété par les zones reprises de la commande copiée ; l'en-tête
// s'enregistre avec les contrôles de la création.
// ÉCART (demande de David, 19/11) : les lignes peuvent être recopiées aussi, en option (le RPG ne copiait que l'en-tête ;
// les lignes se dupliquaient une à une, option 3 de NEG520). Chaque ligne passe par les contrôles de la saisie (CTL520) ;
// un refus annule la commande commencée.
// =====================================================================
public interface ICopieCommande
{
    // Contrôles du client (comme l'écran 1 d'une création : clôture, qualité, encours, enseigne) et en-tête proposé.
    // SaisieInvalideException (Forcable) : qualité client 1 ou 5, à confirmer puis recommencer avec forcerQualite.
    // RegleMetierException si la commande n'existe pas, n'est pas accessible ou si l'utilisateur ne peut pas créer.
    Task<PreparationCopie> PreparerAsync(CleCommande source, bool forcerQualite = false, CancellationToken ct = default,
        bool forcerEncours = false);

    // Création de la commande, de ses paramètres de facturation automatique et, si demandé, de ses lignes.
    // SaisieInvalideException : zone de l'en-tête (Zone = propriété de EnteteSaisie) ; avertissement d'une ligne
    // (Forcable, Zone = « n° de ligne copiée:code ») à accepter dans AvertissementsAcceptes puis recommencer.
    // RegleMetierException : ligne refusée (la commande commencée est supprimée).
    Task<ResultatCopie> CopierAsync(DemandeCopie demande, CancellationToken ct = default);
}

// Lignes copiables : toutes sauf les appels de livraison (ils appartiennent à la ligne « à la demande » d'origine)
public sealed record PreparationCopie(CleCommande Source, EnteteSaisie Entete, int LignesCopiables, int AppelsNonCopies);

public sealed class DemandeCopie
{
    public CleCommande Source { get; init; } = new(0, "");
    public EnteteSaisie Entete { get; set; } = new();
    public bool AvecLignes { get; set; }

    // Date de livraison de toutes les lignes copiées (obligatoire avec les lignes)
    public DateOnly? DateLivraisonLignes { get; set; }

    // Avertissements des lignes acceptés, ligne par ligne : « n° de ligne copiée:code »
    public HashSet<string> AvertissementsAcceptes { get; set; } = [];
}

// Remarques : ce qui n'a pas pu être repris (paramètres de facturation automatique refusés...), la commande étant créée
public sealed record ResultatCopie(CleCommande Commande, int LignesCopiees, IReadOnlyList<string> Remarques);

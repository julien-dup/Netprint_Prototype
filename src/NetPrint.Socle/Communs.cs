namespace NetPrint.Socle;

// Résultat d'une recherche : pas de pagination (charte d'interface), mais un garde-fou côté serveur.
public sealed record ResultatRecherche<T>(IReadOnlyList<T> Lignes, bool Tronque);

public static class LimitesRecherche
{
    // Au-delà, la liste est coupée et l'écran demande d'affiner les critères
    public const int Maximum = 10_000;
}

// Règle métier non respectée : le message est affiché tel quel à l'utilisateur
public class RegleMetierException(string message) : Exception(message);

// Droit refusé : une règle métier (affichée telle quelle dans les écrans), traduite en 403 et non 404 par les API
public sealed class AccesRefuseException(string message) : RegleMetierException(message);

// Droits illisibles (panne de la base, modèle incohérent) : l'action est refusée, mais ce n'est pas un refus de droit.
// Règle métier pour que les écrans affichent le message tel quel ; Cause = l'erreur d'origine, pour le journal.
public sealed class DroitsIndisponiblesException(string message, Exception? cause = null) : RegleMetierException(message)
{
    public Exception? Cause { get; } = cause;
}

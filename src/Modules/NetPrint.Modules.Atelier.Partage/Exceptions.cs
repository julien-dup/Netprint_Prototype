namespace NetPrint.Modules.Atelier.Partage;

// Réponses de l'API traduites pour les écrans de la tablette (toutes les versions)
public sealed class SessionAtelierExpireeException() : Exception("Session expirée : reconnectez-vous.");

public sealed class AccesAtelierRefuseException(string message) : Exception(message);

// Refus métier (unité absente, statut interdit…) ; Sscc = unité en cause, pour remettre le curseur dessus
public sealed class RefusAtelierException(string message, string sscc = "") : Exception(message)
{
    public string Sscc { get; } = sscc;
}

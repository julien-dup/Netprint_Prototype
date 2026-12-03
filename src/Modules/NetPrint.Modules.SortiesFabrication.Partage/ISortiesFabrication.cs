namespace NetPrint.Modules.SortiesFabrication.Partage;

// Service des sorties de fabrication, vu par les écrans. Deux implémentations :
//   - serveur (NetPrint.Modules.SortiesFabrication) : règles et DB2, utilisé directement par les écrans du PC ;
//   - tablette (NetPrint.Modules.SortiesFabrication.Client) : appels HTTP à l'API du module, qui délègue au serveur.
// Les règles ne sont jamais dans le client : le code WebAssembly est téléchargé dans le navigateur.
public interface ISortiesFabrication
{
    // Opérateur et société de la session (bandeau de la tablette). Session absente ou expirée : SessionAtelierExpireeException.
    Task<SessionAtelier> SessionAsync(CancellationToken ct = default);

    // OF à saisir (contrôles de DOS600 / SortiesFabrication au chargement). Refus (OF absent, soldé, sous-traité, en cours
    // de modification…) : SortieRefuseeException avec le message.
    Task<OfSortie> ChargerAsync(int numero, string cle, bool avecSoldes, CancellationToken ct = default);

    // Recherche d'OF (bouton « ⋯ » du n° d'OF) : au plus LimitesRechercheOfs.Lignes, les plus récents d'abord
    Task<IReadOnlyList<OfTrouve>> RechercherOfsAsync(RechercheOfs criteres, CancellationToken ct = default);

    // Enregistrement des sorties saisies : erreurs de saisie dans le résultat (rien n'est écrit), sinon tout est écrit en
    // une transaction. Refus global (OF modifié ailleurs, verrou) : SortieRefuseeException.
    Task<ResultatSaisieSorties> EnregistrerAsync(SaisieSorties saisie, CancellationToken ct = default);
}

// CompteGeneral : compte général des clients de la session (préposé dans les recherches par client)
public sealed record SessionAtelier(string Profil, int Societe, string NomSociete, int CompteGeneral = 0);

// Réponses de l'API traduites pour les écrans de la tablette
public sealed class SessionAtelierExpireeException() : Exception("Session expirée : reconnectez-vous.");

public sealed class AccesAtelierRefuseException(string message) : Exception(message);

public sealed class SortieRefuseeException(string message) : Exception(message);

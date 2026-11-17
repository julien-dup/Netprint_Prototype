using NetPrint.Socle.Documents;

namespace NetPrint.Modules.Ventes.Contrats;

// =====================================================================
// Envoi des offres de prix par e-mail (lot O4) : reprise d'ApercuNew (envoi d'une offre depuis Offre.exe) et du projet
// Envoioffres (envoi groupé des offres d'un tiers sur une période). Comme les ARC, les BL et les factures : brouillon
// Outlook (.eml, sans serveur) ou envoi par le serveur SMTP de la société (garde-fou Messagerie:Mode), et chaque offre
// tracée dans le journal ENV100 (type « OFR », RDOSS = n° de devis, ENDCLE = version) avec le PDF tel qu'il est parti.
// Destinataires : contacts du tiers habilités aux offres (PRT051F.CNOFFRE), cochés d'office s'ils sont destinataires
// par défaut (CNOFFRED). Le message ne porte que les offres : pas de pièce jointe de société (Julien, 17/11).
// =====================================================================
public interface IEnvoiOffres
{
    // Offres à envoyer : une seule (depuis le devis) ou plusieurs du même tiers (envoi groupé)
    Task<OptionsEnvoiOffre> OptionsAsync(IReadOnlyList<CleOffre> offres, CancellationToken ct = default);
    Task<DocumentGenere> PreparerMessageAsync(IReadOnlyList<CleOffre> offres, IReadOnlyList<string> destinataires,
        IReadOnlyList<string> copies, CancellationToken ct = default);
    Task EnvoyerAsync(IReadOnlyList<CleOffre> offres, IReadOnlyList<string> destinataires, IReadOnlyList<string> copies,
        CancellationToken ct = default);

    // PDF tel qu'il a été envoyé (journal ENV100)
    Task<DocumentGenere?> PdfEnvoyeAsync(int numero, int version, long id, CancellationToken ct = default);

    // Envoi groupé (Envoioffres) : les offres d'un client ou d'un prospect sur une période de date de devis,
    // devis passés en commande exclus (le filtre était resté en commentaire dans Envoioffres)
    Task<IReadOnlyList<OffreAEnvoyer>> RechercherAsync(CriteresEnvoiOffres criteres, CancellationToken ct = default);

    // Tiers d'un devis, pour ouvrir l'envoi groupé sur son client ou son prospect ; null si le devis n'existe pas
    Task<CriteresEnvoiOffres?> TiersDuDevisAsync(int numero, int version, CancellationToken ct = default);
}

// Une offre : le devis et sa version (l'offre vaut pour toutes les hypothèses)
public sealed record CleOffre(int Numero, int Version);

// Propose : contact coché d'office (destinataire par défaut du tiers pour les offres)
public sealed record ContactOffre(string Nom, string Email, bool ParDefaut, bool Propose);

// Devis : « 15452/0 » dans l'historique d'un envoi groupé (vide pour l'envoi d'une seule offre)
public sealed record EnvoiOffreJournalise(long Id, DateTime Date, string Profil, string Canal, string Statut, string Destinataires,
    string Copies, string Redirection, string Erreur, bool AvecPdf, int Numero, int Version, string Devis = "");

public sealed record OptionsEnvoiOffre(
    string Tiers, IReadOnlyList<ContactOffre> Contacts, bool MessagerieDisponible, string RaisonIndisponible, string Expediteur,
    string? Redirection, IReadOnlyList<EnvoiOffreJournalise> Historique);

// Client (compte général + auxiliaire) ou prospect, et période de date de devis (D5000F.DEDATA/M/J)
public sealed record CriteresEnvoiOffres(int CompteGeneral, int CompteClient, int Prospect, DateOnly? Du, DateOnly? Au);

// Une offre proposée à l'envoi groupé ; Langue : « fr » ou « en »
public sealed record OffreAEnvoyer(int Numero, int Version, string Langue, DateOnly? DateDevis, string Designation, string Tiers);

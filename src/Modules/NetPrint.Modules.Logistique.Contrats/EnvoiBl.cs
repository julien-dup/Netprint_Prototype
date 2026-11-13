using NetPrint.Socle.Documents;

namespace NetPrint.Modules.Logistique.Contrats;

// =====================================================================
// Envoi d'un BL par e-mail (EXP010S option EE → EXP030 en PDF → SNDEMAIL), comme l'ARC : brouillon Outlook (.eml, sans
// serveur) ou envoi par le serveur SMTP de la société (garde-fou Messagerie:Mode) ; chaque envoi tracé dans le journal ENV100
// avec le PDF ; le BL envoyé est marqué édité, comme le faisait le RPG. Refusé à qui ne voit qu'une partie du BL.
// =====================================================================
public interface IEnvoiBl
{
    Task<OptionsEnvoiBl> OptionsAsync(int numeroBl, CancellationToken ct = default);
    Task<DocumentGenere> PreparerMessageAsync(int numeroBl, IReadOnlyList<string> destinataires, IReadOnlyList<string> copies, CancellationToken ct = default);
    Task EnvoyerAsync(int numeroBl, IReadOnlyList<string> destinataires, IReadOnlyList<string> copies, CancellationToken ct = default);
    Task<DocumentGenere?> PdfEnvoyeAsync(int numeroBl, long id, CancellationToken ct = default);

    // Remarque de David (13/11) : envoi groupé, comme EnvoideBL (WinDev) : plusieurs BL d'un même client dans un seul
    // message, un PDF par BL ; chaque BL tracé dans ENV100 et marqué édité à l'envoi direct
    Task<OptionsEnvoiBl> OptionsAsync(IReadOnlyList<int> numeros, CancellationToken ct = default);
    Task<DocumentGenere> PreparerMessageAsync(IReadOnlyList<int> numeros, IReadOnlyList<string> destinataires, IReadOnlyList<string> copies,
        CancellationToken ct = default);
    Task EnvoyerAsync(IReadOnlyList<int> numeros, IReadOnlyList<string> destinataires, IReadOnlyList<string> copies, CancellationToken ct = default);
}

// Propose : contact coché d'office (contacts « par défaut » du client pour les BL)
public sealed record ContactBl(string Nom, string Email, bool ParDefaut, bool Propose);

// Document : n° du pré-BL ou du BL dans un envoi groupé (0 pour l'envoi d'un seul BL)
public sealed record EnvoiBlJournalise(long Id, DateTime Date, string Profil, string Canal, string Statut, string Destinataires, string Copies,
    string Redirection, string Erreur, bool AvecPdf, int Document = 0);

public sealed record OptionsEnvoiBl(
    IReadOnlyList<ContactBl> Contacts, bool MessagerieDisponible, string RaisonIndisponible, string Expediteur, string? Redirection,
    IReadOnlyList<EnvoiBlJournalise> Historique);

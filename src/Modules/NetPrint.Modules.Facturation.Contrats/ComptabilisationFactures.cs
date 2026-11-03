using NetPrint.Socle.Documents;

namespace NetPrint.Modules.Facturation.Contrats;

// =====================================================================
// Comptabilisation des factures de vente (FAC210 → FAC212 → FAC21C) : factures éditées pas encore comptabilisées, ou déjà
// comptabilisées pour une regénération (critère « comptabilisées le » pour retrouver un passage raté). Le journal partiel
// (FAC211P2) liste les factures et le récapitulatif des comptes utilisés, pour vérifier avant de comptabiliser ; il n'écrit rien.
// Droit PRT000P1 du programme FAC210 (AOPT01 = « ** » : interdit).
// =====================================================================
public interface IComptabilisationFactures
{
    // Écritures calculées des factures choisies, par section (mois × factures / avoirs), avec leurs anomalies ; n'écrit rien
    Task<JournalPartiel> PreparerAsync(CriteresComptabilisation criteres, CancellationToken ct = default);

    // Journal partiel en PDF, mêmes critères
    Task<DocumentGenere> EditerJournalAsync(CriteresComptabilisation criteres, CancellationToken ct = default);
}

public sealed class CriteresComptabilisation
{
    public DateOnly? Du { get; set; }
    public DateOnly? Au { get; set; }
    public int? NumeroDu { get; set; }
    public int? NumeroAu { get; set; }
    public string? Profil { get; set; }              // utilisateur qui a créé les factures (FDPROF)
    public bool Regeneration { get; set; }           // factures déjà comptabilisées
    public DateOnly? ComptabiliseesLe { get; set; }  // regénération : date de la comptabilisation (FDCODA/M/J)
}

// Écriture : compte « général auxiliaire », nature (Client, Ventes, Port, Autre, Tva, Escompte), sens D / C
public sealed record EcritureJournal(string Compte, string Nature, char Sens, decimal Montant);

// Facture du journal : montants positifs (un avoir est dans une section « avoirs ») ; Base : base de TVA (HT − escompte + port
// taxable) ; Piece : n° de pièce comptable ; Anomalies : la facture ne peut pas être comptabilisée
public sealed record LigneJournal(int Numero, DateOnly Date, bool Avoir, string Client, string Nom, decimal Ht, decimal PortTaxable,
    decimal PortExonere, decimal Escompte, decimal Base, decimal Tva, decimal Ttc, string Journal, string Piece,
    IReadOnlyList<EcritureJournal> Ecritures, IReadOnlyList<string> Anomalies);

public sealed record TotauxJournal(int Nombre, decimal Ht, decimal PortTaxable, decimal PortExonere, decimal Escompte, decimal Base,
    decimal Tva, decimal Ttc);

// Total d'un compte : débit et crédit cumulés (non compensés)
public sealed record TotalCompte(string Compte, decimal Debit, decimal Credit);

public sealed record SectionJournal(int Annee, int Mois, bool Avoirs, IReadOnlyList<LigneJournal> Lignes, TotauxJournal Totaux,
    IReadOnlyList<TotalCompte> Comptes);

// Comptes : récapitulatif de toutes les sections ; Tronque : plus de factures que la limite, critères à affiner
public sealed record JournalPartiel(IReadOnlyList<ErreurLancement> Erreurs, IReadOnlyList<SectionJournal> Sections,
    IReadOnlyList<TotalCompte> Comptes, bool Tronque, string Societe, bool Regeneration)
{
    public int NombreFactures => Sections.Sum(s => s.Lignes.Count);
    public int NombreAnomalies => Sections.Sum(s => s.Lignes.Count(l => l.Anomalies.Count > 0));
}

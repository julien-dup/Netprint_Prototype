using System.Globalization;
using NetPrint.Socle.Documents;

namespace NetPrint.Modules.Facturation.Contrats;

// =====================================================================
// Comptabilisation des factures de vente (FAC210 → FAC212 → FAC21C) : factures éditées pas encore comptabilisées, ou déjà
// comptabilisées pour une regénération (critère « comptabilisées le » pour retrouver un passage raté). Le journal partiel
// (FAC211P2) liste les factures et le récapitulatif des comptes utilisés, pour vérifier avant de comptabiliser ; il n'écrit rien.
// Droits : DroitsFacturationCatalogue.PreparerComptabilisation et Comptabiliser (ex-programme FAC210).
// =====================================================================
public interface IComptabilisationFactures
{
    // Écritures calculées des factures choisies, par section (mois × factures / avoirs), avec leurs anomalies ; n'écrit rien
    Task<JournalPartiel> PreparerAsync(CriteresComptabilisation criteres, CancellationToken ct = default);

    // Journal partiel en PDF, mêmes critères
    Task<DocumentGenere> EditerJournalAsync(CriteresComptabilisation criteres, CancellationToken ct = default);

    // Écrit les pièces des factures choisies dans le sas de la comptabilité (ANA230) et les marque comptabilisées, en une
    // transaction : tout ou rien. Comptabilité Sage (PTYPEC 10) : fichier d'import des écritures rendu dans le résultat, factures
    // marquées comptabilisées (regénération : fichier refait seulement ; NetPrint ne sait pas ce qui est déjà importé dans Sage, aucune
    // facture n'est écartée). Factures dont la pièce est déjà en comptabilité : écartées. Regénération : la pièce encore dans
    // le sas est remplacée. Refusé si une facture a une anomalie, si la liste dépasse la limite, ou si les factures ne sont plus
    // celles de la préparation (preparees : factures du lot montrées à l'utilisateur, avec leur TTC)
    Task<ResultatComptabilisation> ComptabiliserAsync(CriteresComptabilisation criteres, IReadOnlyCollection<FacturePreparee> preparees,
        CancellationToken ct = default);

    // Messages inter-sociétés refaits pour des factures déjà comptabilisées (regénération), sans rien réécrire : n° interne de la
    // pièce relu en comptabilité (sas, chronologue ou historique)
    Task<IReadOnlyList<DocumentGenere>> MessagesInterSocietesAsync(CriteresComptabilisation criteres, CancellationToken ct = default);
}

public sealed record FacturePreparee(int Numero, DateOnly Date, decimal Ttc);

// Remplacees : regénération, pièces qui étaient encore dans le sas ; Fichiers : comptabilité Sage, fichiers d'import à remettre à
// l'utilisateur (Sage 100 : les écritures ; Sage 500 : les écritures et les clients) ; Echanges : factures inter-sociétés, un message
// (.eml non envoyé) par société acheteuse avec ses écritures d'achat et les PDF ; ErreurEchanges : comptabilisation faite mais
// messages pas préparés
public sealed record ResultatComptabilisation(int Factures, int Ecritures, decimal Debit, int Remplacees = 0, IReadOnlyList<DocumentGenere>? Fichiers = null,
    IReadOnlyList<DocumentGenere>? Echanges = null, string? ErreurEchanges = null);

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

// Écriture : compte « général auxiliaire » et son général, nature (Client, Ventes, Port, Autre, Tva, Escompte), sens D / C
public sealed record EcritureJournal(string Compte, int General, string Nature, char Sens, decimal Montant);

// Pièce de la facture côté comptabilité (société comptable, folio PRT, code EB, journal, n° de pièce, date) : absente, encore
// dans le sas (ANA230), ou déjà intégrée (chronologue ANA220 ou historique ANA200)
public enum EtatEnComptabilite { Absente, DansLeSas, Integree }

// Facture du journal : montants positifs (un avoir est dans une section « avoirs ») ; Base : base de TVA (HT − escompte + port
// taxable) ; Piece : n° de pièce comptable ; Anomalies : la facture ne peut pas être comptabilisée ; Ecartee : sa pièce est déjà en
// comptabilité (intégrée, ou dans le sas hors regénération) : elle ne sera pas écrite, sans empêcher les autres ; SocieteAcheteuse :
// client société du groupe (FACCI1), ses écritures d'achat lui seront transmises
public sealed record LigneJournal(int Numero, DateOnly Date, bool Avoir, string Client, string Nom, decimal Ht, decimal PortTaxable,
    decimal PortExonere, decimal Escompte, decimal Base, decimal Tva, decimal Ttc, string Journal, string Piece,
    IReadOnlyList<EcritureJournal> Ecritures, IReadOnlyList<string> Anomalies, EtatEnComptabilite Etat = EtatEnComptabilite.Absente,
    bool Ecartee = false, int SocieteAcheteuse = 0);

public sealed record TotauxJournal(int Nombre, decimal Ht, decimal PortTaxable, decimal PortExonere, decimal Escompte, decimal Base,
    decimal Tva, decimal Ttc);

// Total d'un compte : débit et crédit cumulés (non compensés) ; auxiliaires regroupés sous leur général
public sealed record TotalCompte(string Compte, decimal Debit, decimal Credit);

// Section : une société comptable (PCRITB, ou celle de l'enseigne), un mois, factures ou avoirs ; Comptes : ceux des factures
// comptabilisables de la section ; AutreSociete : société comptable différente de celle de la session (montrée dans le titre)
public sealed record SectionJournal(int SocieteComptable, bool AutreSociete, int Annee, int Mois, bool Avoirs, IReadOnlyList<LigneJournal> Lignes,
    TotauxJournal Totaux, IReadOnlyList<TotalCompte> Comptes)
{
    public string Libelle
    {
        get
        {
            var m = new DateOnly(Annee, Mois, 1).ToString("MMMM yyyy", CultureInfo.GetCultureInfo("fr-FR"));
            return $"{char.ToUpper(m[0])}{m[1..]} — {(Avoirs ? "avoirs" : "factures")}{(AutreSociete ? $" (société comptable {SocieteComptable})" : "")}";
        }
    }
}

// Comptes : récapitulatif des factures comptabilisables de toutes les sections (préfixé par la société comptable s'il y en a
// plusieurs) ; Tronque : plus de factures que la limite, critères à affiner ; Refus : raison pour laquelle ce lot ne peut pas être
// comptabilisé (anomalie, liste coupée, société hors comptabilité intégrée…), null s'il peut l'être
public sealed record JournalPartiel(IReadOnlyList<ErreurLancement> Erreurs, IReadOnlyList<SectionJournal> Sections,
    IReadOnlyList<TotalCompte> Comptes, bool Tronque, string Societe, bool Regeneration, string? Refus = null, bool VersSage = false)
{
    // Factures du lot à écrire (sans les écartées)
    public IEnumerable<FacturePreparee> Factures => Sections.SelectMany(s => s.Lignes).Where(l => !l.Ecartee)
        .Select(l => new FacturePreparee(l.Numero, l.Date, l.Ttc));
    public int NombreEcartees => Sections.Sum(s => s.Lignes.Count(l => l.Ecartee));

    public int NombreFactures => Sections.Sum(s => s.Lignes.Count);
    public int NombreAnomalies => Sections.Sum(s => s.Lignes.Count(l => l.Anomalies.Count > 0 && !l.Ecartee));
}

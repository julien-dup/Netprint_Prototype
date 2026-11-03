using NetPrint.Modules.Facturation.Contrats;
using NetPrint.Modules.Facturation.Donnees;
using NetPrint.Modules.Facturation.Impressions;
using NetPrint.Noyau.Societes;
using NetPrint.Socle;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Facturation.Services;

// =====================================================================
// Comptabilisation des factures (FAC210) : sélection des factures éditées, écritures calculées (EcrituresFacture), journal partiel
// (JournalComptable, FAC211P2). Droit : programme FAC210 de PRT000P1 (AOPT01 = « ** » interdit). Pas de limite au représentant :
// la comptabilisation porte sur toutes les factures de la société.
// =====================================================================
internal sealed class ComptabilisationService(ComptabilisationDb2 donnees, DroitsFacturationDb2 droits, ISocietes societes,
    IUtilisateurCourant utilisateur) : IComptabilisationFactures
{
    public const string Programme = "FAC210";
    public const int Maxi = LimitesRecherche.Maximum;

    public async Task<JournalPartiel> PreparerAsync(CriteresComptabilisation criteres, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (DroitsFacturationDb2.ToutInterdit(await droits.OptionsProgrammeAsync(Programme, u.Profil, ct)))
            throw new RegleMetierException($"Vous n'avez pas le droit de comptabiliser les factures ({Programme}).");
        if (Controler(criteres) is { } erreur) return new JournalPartiel([erreur], [], [], false, "", criteres.Regeneration);
        var nom = await societes.LireNomAsync(u.Societe, ct) ?? $"Société {u.Societe}";
        var lu = await donnees.LireAsync(u.Societe, Selection(criteres), Maxi, ct)
                 ?? throw new RegleMetierException($"La société {u.Societe} n'a pas de paramètres de facturation (FAC010).");
        var pieces = lu.Factures.Select(f => (f.Entete, EcrituresFacture.Calculer(f.Entete, f.Lignes, lu.Societe.Parametres), f.SocieteComptable))
            .ToList();
        return JournalComptable.Construire(pieces, u.Societe, nom, criteres.Regeneration, lu.Tronque);
    }

    public async Task<DocumentGenere> EditerJournalAsync(CriteresComptabilisation criteres, CancellationToken ct = default)
    {
        var journal = await PreparerAsync(criteres, ct);
        if (journal.Erreurs.Count > 0) throw new RegleMetierException(journal.Erreurs[0].Message);
        var titre = Periode(criteres);
        return await Task.Run(() => DocumentsPdf.Generer($"Journal partiel des ventes {titre}.pdf".Replace('/', '-'),
            new DocumentJournalPartiel(journal, titre, DateTime.Now)), ct);
    }

    // Une période ou une plage de n° est demandée (sans quoi toutes les factures de la société seraient lues)
    public static ErreurLancement? Controler(CriteresComptabilisation c)
    {
        if (c.Du is null && c.Au is null && c.NumeroDu is null && c.NumeroAu is null && c.ComptabiliseesLe is null)
            return new ErreurLancement(nameof(c.Du), "Indiquez une période de factures ou une plage de n°.");
        if (c.Du > c.Au) return new ErreurLancement(nameof(c.Du), "Période : le début est après la fin.");
        if (c.NumeroDu > c.NumeroAu) return new ErreurLancement(nameof(c.NumeroDu), "N° de facture : le début est après la fin.");
        if (c.ComptabiliseesLe is not null && !c.Regeneration)
            return new ErreurLancement(nameof(c.ComptabiliseesLe), "La date de comptabilisation ne sert qu'à regénérer des factures déjà comptabilisées.");
        return null;
    }

    private static SelectionComptabilisation Selection(CriteresComptabilisation c) =>
        new(c.Du, c.Au, c.NumeroDu, c.NumeroAu, c.Profil, c.Regeneration, c.ComptabiliseesLe);

    // Libellé des critères pour le titre du journal
    public static string Periode(CriteresComptabilisation c)
    {
        var morceaux = new List<string>();
        if (c.Du is { } du && c.Au is { } au) morceaux.Add($"du {du:dd/MM/yyyy} au {au:dd/MM/yyyy}");
        else if (c.Du is { } d) morceaux.Add($"à partir du {d:dd/MM/yyyy}");
        else if (c.Au is { } a) morceaux.Add($"jusqu'au {a:dd/MM/yyyy}");
        if (c.NumeroDu is not null || c.NumeroAu is not null) morceaux.Add($"n° {c.NumeroDu?.ToString() ?? "…"} à {c.NumeroAu?.ToString() ?? "…"}");
        if (!string.IsNullOrWhiteSpace(c.Profil)) morceaux.Add($"utilisateur {c.Profil.Trim().ToUpperInvariant()}");
        if (c.ComptabiliseesLe is { } le) morceaux.Add($"comptabilisées le {le:dd/MM/yyyy}");
        return string.Join(", ", morceaux);
    }
}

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
        if (Controler(criteres) is { } erreur)
        {
            await ProfilAutoriseAsync(ct);
            return new JournalPartiel([erreur], [], [], false, "", criteres.Regeneration);
        }
        var (u, lu, pieces, etats) = await LireAsync(criteres, ct);
        var nom = await societes.LireNomAsync(u.Societe, ct) ?? $"Société {u.Societe}";
        var journal = JournalComptable.Construire([.. pieces.Select(p => (p.Facture, p.Piece, p.SocieteComptable))], u.Societe, nom,
            criteres.Regeneration, lu.Tronque, etats);
        var lot = Lot(pieces, etats, criteres.Regeneration);
        return journal with { Refus = Refus(lu.Societe, lot, pieces.Count - lot.Count, lu.Tronque), VersSage = lu.Societe.Type == FichierSage.Type };
    }

    public async Task<DocumentGenere> EditerJournalAsync(CriteresComptabilisation criteres, CancellationToken ct = default)
    {
        var journal = await PreparerAsync(criteres, ct);
        if (journal.Erreurs.Count > 0) throw new RegleMetierException(journal.Erreurs[0].Message);
        var titre = Periode(criteres);
        return await Task.Run(() => DocumentsPdf.Generer($"Journal partiel des ventes {titre}.pdf".Replace('/', '-'),
            new DocumentJournalPartiel(journal, titre, DateTime.Now)), ct);
    }

    public async Task<ResultatComptabilisation> ComptabiliserAsync(CriteresComptabilisation criteres, IReadOnlyCollection<FacturePreparee> preparees,
        CancellationToken ct = default)
    {
        if (Controler(criteres) is { } erreur) throw new RegleMetierException(erreur.Message);
        var (u, lu, pieces, etats) = await LireAsync(criteres, ct, ecriture: true);
        var lot = Lot(pieces, etats, criteres.Regeneration);
        if ((Refus(lu.Societe, lot, pieces.Count - lot.Count, lu.Tronque) ?? Changees(lot, preparees)) is { } refus)
            throw new RegleMetierException(refus);
        var maintenant = DateTime.Now;
        if (lu.Societe.Type == FichierSage.Type)
        {
            // Fichier fait avant la marque : une erreur de lecture ou de format ne laisse aucune facture marquée sans fichier
            var (references, nomCourt) = await donnees.ReferencesSageAsync(u.Societe, lot, ct);
            var fichier = new DocumentGenere(FichierSage.Nom(nomCourt, maintenant), FichierSage.Generer(lot, lu.Societe.Parametres.JournalVentes, references));
            await donnees.MarquerComptabiliseesAsync(u.Societe, lot, criteres.Regeneration, maintenant, ct);
            return new ResultatComptabilisation(lot.Count, lot.Sum(p => p.Piece.Ecritures.Count), lot.Sum(p => p.Piece.Debit), Fichier: fichier);
        }
        var ecrites = await donnees.EcrireAsync(u.Societe, lot, criteres.Regeneration, maintenant, ct);
        return new ResultatComptabilisation(ecrites.Count, ecrites.Sum(e => e.Lignes), lot.Sum(p => p.Piece.Debit), ecrites.Count(e => e.Remplacee));
    }

    // Factures à écrire : sans celles dont la pièce est déjà en comptabilité (intégrée, ou dans le sas hors regénération)
    public static List<PieceAEcrire> Lot(IReadOnlyList<PieceAEcrire> pieces,
        IReadOnlyDictionary<(int Numero, DateOnly Date), EtatEnComptabilite> etats, bool regeneration) =>
        [.. pieces.Where(p => !JournalComptable.Ecartee(etats.GetValueOrDefault((p.Facture.Numero, p.Facture.Date)), regeneration))];

    // Droit (FAC210 ; pour écrire, option MAJ en plus), puis factures choisies, leurs écritures calculées et l'état de leur pièce en
    // comptabilité (comptabilité intégrée seulement)
    private async Task<(UtilisateurConnecte U, (SocieteComptabilisation Societe, List<FactureAComptabiliser> Factures, bool Tronque) Lu,
        List<PieceAEcrire> Pieces, Dictionary<(int Numero, DateOnly Date), EtatEnComptabilite> Etats)> LireAsync(CriteresComptabilisation criteres,
        CancellationToken ct, bool ecriture = false)
    {
        var u = await ProfilAutoriseAsync(ct, ecriture);
        var lu = await donnees.LireAsync(u.Societe, Selection(criteres), Maxi, ct)
                 ?? throw new RegleMetierException($"La société {u.Societe} n'a pas de paramètres de facturation (FAC010).");
        var pieces = lu.Factures.Select(f => new PieceAEcrire(f.Entete, f.SocieteComptable,
            EcrituresFacture.Calculer(f.Entete, f.Lignes, lu.Societe.Parametres))).ToList();
        var etats = lu.Societe.Type == ComptaIntegree && pieces.Count > 0 ? await donnees.EtatsAsync(pieces, ct) : [];
        return (u, lu, pieces, etats);
    }

    private async Task<UtilisateurConnecte> ProfilAutoriseAsync(CancellationToken ct, bool ecriture = false)
    {
        var u = await utilisateur.ExigerAsync();
        var options = await droits.OptionsProgrammeAsync(Programme, u.Profil, ct);
        if (DroitsFacturationDb2.ToutInterdit(options) || ecriture && DroitsFacturationDb2.MajInterdite(options))
            throw new RegleMetierException($"Vous n'avez pas le droit de comptabiliser les factures ({Programme}).");
        return u;
    }

    // Types repris : comptabilité intégrée (FAC010.PTYPEC = 15, sas ANA230 d'ANA11F) et fichier d'import Sage Ligne 100 (10, société
    // 55) ; les autres (Sage par FTP 11, inter-sociétés FAC450…) ne le sont pas
    public const int ComptaIntegree = 15;

    // Raison pour laquelle le lot (factures non écartées) ne peut pas être comptabilisé (tout ou rien), null s'il peut l'être
    public static string? Refus(SocieteComptabilisation societe, IReadOnlyList<PieceAEcrire> pieces, int ecartees, bool tronque)
    {
        if (societe.Type is not (ComptaIntegree or FichierSage.Type))
            return $"La comptabilisation de cette société (type {societe.Type} dans les paramètres de facturation) n'est pas encore reprise.";
        if (tronque) return $"Plus de {Maxi} factures : affinez les critères.";
        if (pieces.Count == 0)
            return ecartees > 0 ? "Les factures choisies sont toutes déjà en comptabilité." : "Aucune facture à comptabiliser avec ces critères.";
        var anomalies = pieces.Count(p => !p.Piece.Comptabilisable);
        if (anomalies > 0)
            return $"{anomalies} facture{(anomalies > 1 ? "s ont" : " a")} une anomalie : corrigez-la ou écartez-la avec les critères.";
        // Sage : seul le journal des ventes est écrit (FichierSage) ; sas : celui de chaque pièce, 2 caractères (ANA230)
        if (societe.Type == FichierSage.Type)
            return societe.Parametres.JournalVentes.Length == 0 ? "Journal des ventes absent des paramètres de facturation." : null;
        if (pieces.Select(p => p.Piece.Journal).FirstOrDefault(j => j.Length is 0 or > 2) is { } journal)
            return $"Journal « {journal} » des paramètres de facturation invalide pour la comptabilité (2 caractères).";
        return null;
    }

    // Factures relues différentes de celles montrées à l'utilisateur (n°, date, TTC de l'écriture client)
    public static string? Changees(IReadOnlyList<PieceAEcrire> pieces, IReadOnlyCollection<FacturePreparee> preparees)
    {
        var relues = pieces.Select(p => new FacturePreparee(p.Facture.Numero, p.Facture.Date,
            p.Piece.Ecritures.First(e => e.Nature == NatureEcriture.Client).Montant)).ToHashSet();
        return relues.Count == preparees.Count && relues.SetEquals(preparees)
            ? null : "Les factures ne sont plus celles de la préparation : préparez à nouveau.";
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

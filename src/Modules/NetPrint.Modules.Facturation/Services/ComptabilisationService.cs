using NetPrint.Modules.Facturation.Contrats;
using NetPrint.Modules.Facturation.Donnees;
using NetPrint.Modules.Facturation.Impressions;
using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Societes;
using NetPrint.Socle;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Facturation.Services;

// =====================================================================
// Comptabilisation des factures (FAC210) : sélection des factures éditées, écritures calculées (EcrituresFacture), journal partiel
// (JournalComptable, FAC211P2). Droits (IDroits, ex-FAC210) : préparer, journal et messages inter-sociétés ; comptabiliser (en plus,
// ex-option MAJ). Pas de limite au représentant : la comptabilisation porte sur toutes les factures de la société.
// =====================================================================
internal sealed class ComptabilisationService(ComptabilisationDb2 donnees, IDroits droits, ISocietes societes,
    IUtilisateurCourant utilisateur, EditionFacturesService edition) : IComptabilisationFactures
{
    public const int Maxi = LimitesRecherche.Maximum;

    public async Task<JournalPartiel> PreparerAsync(CriteresComptabilisation criteres, CancellationToken ct = default)
    {
        if (Controler(criteres) is { } erreur)
        {
            await ProfilAutoriseAsync(ct);
            return new JournalPartiel([erreur], [], [], false, "", criteres.Regeneration);
        }
        var (u, lu, pieces, etats, inter) = await LireAsync(criteres, ct);
        var nom = await societes.LireNomAsync(u.Societe, ct) ?? $"Société {u.Societe}";
        var journal = JournalComptable.Construire([.. pieces.Select(p => (p.Facture, p.Piece, p.SocieteComptable))], u.Societe, nom,
            criteres.Regeneration, lu.Tronque, etats);
        var lot = Lot(pieces, etats, criteres.Regeneration);
        return AvecAcheteuses(journal, pieces, inter) with
        {
            Refus = Refus(lu.Societe, lot, pieces.Count - lot.Count, lu.Tronque), VersSage = VersFichier(lu.Societe.Type),
        };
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
        var (u, lu, pieces, etats, inter) = await LireAsync(criteres, ct, ecriture: true);
        var lot = Lot(pieces, etats, criteres.Regeneration);
        if ((Refus(lu.Societe, lot, pieces.Count - lot.Count, lu.Tronque) ?? Changees(lot, preparees)) is { } refus)
            throw new RegleMetierException(refus);
        var maintenant = DateTime.Now;
        if (VersFichier(lu.Societe.Type))
        {
            // Fichiers faits avant la marque : une erreur de lecture ou de format ne laisse aucune facture marquée sans fichier
            var (references, nomCourt) = await donnees.ReferencesSageAsync(u.Societe, lot, ct);
            List<DocumentGenere> fichiers = lu.Societe.Type == FichierSage.Type
                ? [new(FichierSage.Nom(nomCourt, maintenant), FichierSage.Generer(lot, references))]
                : [new(FichierSage500.NomEcritures(nomCourt, maintenant), FichierSage500.Ecritures(lot, lu.Societe.SocieteComptableForcee, references)),
                   new(FichierSage500.NomClients(nomCourt, maintenant), FichierSage500.Clients(await donnees.ClientsSage500Async(u.Societe, lot, ct)))];
            await donnees.MarquerComptabiliseesAsync(u.Societe, lot, criteres.Regeneration, maintenant, ct);
            return new ResultatComptabilisation(lot.Count, lot.Sum(p => p.Piece.Ecritures.Count), lot.Sum(p => p.Piece.Debit), Fichiers: fichiers);
        }
        var ecrites = await donnees.EcrireAsync(u.Societe, lot, criteres.Regeneration, maintenant, ct);
        var resultat = new ResultatComptabilisation(ecrites.Count, ecrites.Sum(e => e.Lignes), lot.Sum(p => p.Piece.Debit), ecrites.Count(e => e.Remplacee));

        // Factures inter-sociétés : messages préparés après l'écriture (elle est faite : une erreur, même une annulation, ne l'annule
        // pas et doit être dite comme telle)
        if (!lot.Any(p => inter.Client(p.Piece) is not null)) return resultat;
        var internes = ecrites.ToDictionary(e => (e.Numero, e.Date), e => e.NumeroInterne);
        try { return resultat with { Echanges = await EchangesAsync(lot, internes, inter, ct) }; }
        catch (Exception ex) { return resultat with { ErreurEchanges = $"{ex.Message} {RefaireMessages}" }; }
    }

    public const string RefaireMessages = "Refaites-les avec « Déjà comptabilisées » puis « Messages inter-sociétés » (rien n'est réécrit en comptabilité).";

    public async Task<IReadOnlyList<DocumentGenere>> MessagesInterSocietesAsync(CriteresComptabilisation criteres, CancellationToken ct = default)
    {
        if (!criteres.Regeneration) throw new RegleMetierException("Les messages inter-sociétés se refont sur des factures déjà comptabilisées.");
        if (Controler(criteres) is { } erreur) throw new RegleMetierException(erreur.Message);
        var (_, lu, pieces, _, inter) = await LireAsync(criteres, ct);
        if (lu.Tronque) throw new RegleMetierException($"Plus de {Maxi} factures : affinez les critères.");
        var groupe = pieces.Where(p => inter.Client(p.Piece) is not null).ToList();
        if (groupe.Count == 0) throw new RegleMetierException("Aucune facture inter-sociétés avec ces critères.");
        if (groupe.FirstOrDefault(p => !p.Piece.Comptabilisable) is { } ko)
            throw new RegleMetierException($"La facture {ko.Facture.Numero} a une anomalie : {ko.Piece.Anomalies[0]}");
        var internes = await donnees.NumerosInternesDesPiecesAsync(groupe, ct);
        if (groupe.FirstOrDefault(p => !internes.ContainsKey((p.Facture.Numero, p.Facture.Date))) is { } absente)
            throw new RegleMetierException($"La pièce {absente.Piece.Piece} de la facture {absente.Facture.Numero} n'est pas en comptabilité : regénérez-la.");
        return await EchangesAsync(groupe, internes, inter, ct);
    }

    // Un message par société acheteuse et compte fournisseur : écritures d'achat (CSV) et PDF des factures (FAC450CLP). PDF : même
    // périmètre que l'édition (représentant limité), représentant imposé lu une fois ici, avant la boucle (appelé seulement s'il y a
    // des factures inter-sociétés ; après l'écriture, dans le try de ComptabiliserAsync)
    private async Task<List<DocumentGenere>> EchangesAsync(IReadOnlyList<PieceAEcrire> lot, IReadOnlyDictionary<(int, DateOnly), long> internes,
        ParametresInterSocietes inter, CancellationToken ct)
    {
        var representant = await droits.RepresentantImposeAsync(ct);
        var messages = new List<DocumentGenere>();
        foreach (var g in lot.Where(p => inter.Client(p.Piece) is not null).GroupBy(p => inter.Client(p.Piece)!)
                     .OrderBy(g => g.Key.SocieteAcheteuse).ThenBy(g => g.Key.Fournisseur.General).ThenBy(g => g.Key.Fournisseur.Auxiliaire))
        {
            var c = g.Key;
            var pieces = g.OrderBy(p => p.Facture.Date).ThenBy(p => p.Facture.Numero).ToList();
            var lignes = pieces.SelectMany(p => InterSocietes.Lignes(p.Piece, internes[(p.Facture.Numero, p.Facture.Date)], c, inter));
            var (premiere, derniere) = (pieces.Min(p => p.Facture.Numero), pieces.Max(p => p.Facture.Numero));
            var jointes = new List<PieceJointe>
            {
                new($"Achats société {c.SocieteAcheteuse} - factures {premiere} à {derniere}.csv", InterSocietes.Csv(lignes), "text/csv"),
            };
            foreach (var p in pieces)
            {
                var pdf = await edition.EditerAsync(p.Facture.Numero, p.Facture.Date, representant, ct);
                jointes.Add(new PieceJointe(pdf.Nom, pdf.Contenu));
            }
            var message = new MessageBrouillon(c.Destinataire.Length > 0 ? [c.Destinataire] : [], c.Copie.Length > 0 ? [c.Copie] : [],
                $"Factures inter-sociétés {inter.RaisonSociale}",
                $"Bonjour,\r\n\r\nVeuillez trouver ci-joints les fichiers concernant les factures du n° {premiere} au n° {derniere}.\r\n\r\n"
                + $"Cordialement,\r\n{inter.RaisonSociale}", jointes);
            var nom = $"Factures inter-sociétés société {c.SocieteAcheteuse} {c.Fournisseur}";
            var memes = messages.Count(m => m.Nom.StartsWith(nom, StringComparison.Ordinal));   // même acheteuse, autres destinataires
            messages.Add(message.VersEml($"{nom}{(memes > 0 ? $" ({memes + 1})" : "")}.eml"));
        }
        return messages;
    }

    // Lignes du journal dont le client est une société du groupe : société acheteuse
    private static JournalPartiel AvecAcheteuses(JournalPartiel journal, IReadOnlyList<PieceAEcrire> pieces, ParametresInterSocietes inter)
    {
        var acheteuses = pieces.Where(p => inter.Client(p.Piece) is not null)
            .ToDictionary(p => (p.Facture.Numero, p.Facture.Date), p => inter.Client(p.Piece)!.SocieteAcheteuse);
        if (acheteuses.Count == 0) return journal;
        return journal with
        {
            Sections = [.. journal.Sections.Select(s => s with
            {
                Lignes = [.. s.Lignes.Select(l => acheteuses.TryGetValue((l.Numero, l.Date), out var a) ? l with { SocieteAcheteuse = a } : l)],
            })],
        };
    }

    // Factures à écrire : sans celles dont la pièce est déjà en comptabilité (intégrée, ou dans le sas hors regénération)
    public static List<PieceAEcrire> Lot(IReadOnlyList<PieceAEcrire> pieces,
        IReadOnlyDictionary<(int Numero, DateOnly Date), EtatEnComptabilite> etats, bool regeneration) =>
        [.. pieces.Where(p => !JournalComptable.Ecartee(etats.GetValueOrDefault((p.Facture.Numero, p.Facture.Date)), regeneration))];

    // Droit (préparer ; pour écrire, comptabiliser), puis factures choisies, leurs écritures calculées, l'état de leur pièce en
    // comptabilité et les paramètres inter-sociétés de leurs clients (comptabilité intégrée seulement ; compte d'achat manquant :
    // anomalie de la pièce)
    private async Task<(UtilisateurConnecte U, (SocieteComptabilisation Societe, List<FactureAComptabiliser> Factures, bool Tronque) Lu,
        List<PieceAEcrire> Pieces, Dictionary<(int Numero, DateOnly Date), EtatEnComptabilite> Etats, ParametresInterSocietes Inter)>
        LireAsync(CriteresComptabilisation criteres, CancellationToken ct, bool ecriture = false)
    {
        var u = await ProfilAutoriseAsync(ct, ecriture);
        var lu = await donnees.LireAsync(u.Societe, Selection(criteres), Maxi, ct)
                 ?? throw new RegleMetierException($"La société {u.Societe} n'a pas de paramètres de facturation (FAC010).");
        var pieces = lu.Factures.Select(f => new PieceAEcrire(f.Entete, f.SocieteComptable,
            EcrituresFacture.Calculer(f.Entete, f.Lignes, lu.Societe.Parametres))).ToList();
        if (lu.Societe.Type != ComptaIntegree || pieces.Count == 0) return (u, lu, pieces, [], ParametresInterSocietes.Aucun);
        var etats = await donnees.EtatsAsync(pieces, ct);
        var inter = await donnees.InterSocietesAsync(u.Societe, pieces.Select(p => p.Piece.Client), ct);
        pieces = [.. pieces.Select(p => InterSocietes.Anomalies(p.Piece, inter) is { Count: > 0 } a
            ? p with { Piece = p.Piece with { Anomalies = [.. p.Piece.Anomalies, .. a] } } : p)];
        return (u, lu, pieces, etats, inter);
    }

    // Même message pour la lecture et l'écriture, comme avant la conversion
    private async Task<UtilisateurConnecte> ProfilAutoriseAsync(CancellationToken ct, bool ecriture = false)
    {
        var u = await utilisateur.ExigerAsync();
        await droits.ExigerAsync(ecriture ? DroitsFacturationCatalogue.Comptabiliser : DroitsFacturationCatalogue.PreparerComptabilisation,
            "Vous n'avez pas le droit de comptabiliser les factures (FAC210).", ct);
        return u;
    }

    // Types repris : comptabilité intégrée (FAC010.PTYPEC = 15, sas ANA230 d'ANA11F), fichier d'import Sage Ligne 100 (10, FAC216) et
    // fichiers Sage ligne 500 (18, FAC217 / FAC217CLI, société 1) ; les autres (Sage par FTP 11, inter-sociétés FAC450…) ne le sont pas
    public const int ComptaIntegree = 15;

    // Comptabilité hors NetPrint : fichiers d'import remis à l'utilisateur au lieu d'écrire dans le sas
    public static bool VersFichier(int type) => type is FichierSage.Type or FichierSage500.Type;

    // Raison pour laquelle le lot (factures non écartées) ne peut pas être comptabilisé (tout ou rien), null s'il peut l'être
    public static string? Refus(SocieteComptabilisation societe, IReadOnlyList<PieceAEcrire> pieces, int ecartees, bool tronque)
    {
        if (societe.Type is not (ComptaIntegree or FichierSage.Type or FichierSage500.Type))
            return $"La comptabilisation de cette société (type {societe.Type} dans les paramètres de facturation) n'est pas encore reprise.";
        if (tronque) return $"Plus de {Maxi} factures : affinez les critères.";
        if (pieces.Count == 0)
            return ecartees > 0 ? "Les factures choisies sont toutes déjà en comptabilité." : "Aucune facture à comptabiliser avec ces critères.";
        var anomalies = pieces.Count(p => !p.Piece.Comptabilisable);
        if (anomalies > 0)
            return $"{anomalies} facture{(anomalies > 1 ? "s ont" : " a")} une anomalie : corrigez-la ou écartez-la avec les critères.";
        // Journal de chaque pièce pris dans FAC010 (PJALV pour une facture, PJALA pour un avoir), jamais inventé ; sas : 2 caractères (ANA230)
        if (pieces.FirstOrDefault(p => p.Piece.Journal.Length == 0) is { } sansJournal)
            return sansJournal.Facture.Avoir ? "Journal des avoirs (PJALA) absent des paramètres de facturation."
                : "Journal des ventes (PJALV) absent des paramètres de facturation.";
        if (VersFichier(societe.Type)) return null;
        if (pieces.Select(p => p.Piece.Journal).FirstOrDefault(j => j.Length > 2) is { } journal)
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

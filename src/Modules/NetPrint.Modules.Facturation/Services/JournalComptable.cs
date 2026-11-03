using NetPrint.Modules.Facturation.Contrats;

namespace NetPrint.Modules.Facturation.Services;

// =====================================================================
// Journal partiel des ventes (reprise de FAC211P2), sans base : une section par mois et par sorte (factures, puis avoirs), une
// ligne par facture (jour, n°, client, HT, ports, escompte, base et montant de TVA, TTC), le total de la section et le
// récapitulatif des comptes de ses écritures (débit et crédit cumulés, auxiliaires regroupés sous leur compte général) ;
// récapitulatif général en fin de journal. Les comptes sont ceux des écritures calculées (EcrituresFacture), donc exactement
// ceux qui partiront en comptabilité.
// =====================================================================
internal static class JournalComptable
{
    public static JournalPartiel Construire(IReadOnlyList<(EnteteEcritures Facture, PieceComptable Piece)> factures, string societe,
        bool regeneration, bool tronque)
    {
        var sections = factures
            .GroupBy(x => (x.Facture.Date.Year, x.Facture.Date.Month, x.Facture.Avoir))
            .OrderBy(g => g.Key.Year).ThenBy(g => g.Key.Month).ThenBy(g => g.Key.Avoir)
            .Select(g =>
            {
                var lignes = g.OrderBy(x => x.Facture.Date).ThenBy(x => x.Facture.Numero).Select(x => Ligne(x.Facture, x.Piece)).ToList();
                return new SectionJournal(g.Key.Year, g.Key.Month, g.Key.Avoir, lignes, Totaux(lignes), Comptes(lignes.SelectMany(l => l.Ecritures)));
            })
            .ToList();
        return new JournalPartiel([], sections, Comptes(sections.SelectMany(s => s.Lignes).SelectMany(l => l.Ecritures)), tronque, societe,
            regeneration);
    }

    private static LigneJournal Ligne(EnteteEcritures f, PieceComptable p) => new(f.Numero, f.Date, f.Avoir, f.Client.ToString(), f.Nom.Trim(),
        f.Ht, f.PortTaxable, f.PortExonere, f.Escompte, f.Ht - f.Escompte + f.PortTaxable, f.Tva,
        f.Ht + f.PortTaxable + f.PortExonere - f.Escompte + f.Tva, p.Journal, p.Piece,
        [.. p.Ecritures.Select(e => new EcritureJournal(e.Compte.ToString(), e.Nature.ToString(), e.Sens, e.Montant))], p.Anomalies);

    private static TotauxJournal Totaux(IReadOnlyList<LigneJournal> l) => new(l.Count, l.Sum(x => x.Ht), l.Sum(x => x.PortTaxable),
        l.Sum(x => x.PortExonere), l.Sum(x => x.Escompte), l.Sum(x => x.Base), l.Sum(x => x.Tva), l.Sum(x => x.Ttc));

    // Comptes par n° général : les auxiliaires (comptes clients) sont regroupés sous leur général, pour que le récapitulatif montre
    // d'abord les comptes de ventes, de TVA et d'escompte à vérifier
    private static List<TotalCompte> Comptes(IEnumerable<EcritureJournal> ecritures) => [.. ecritures
        .GroupBy(e => e.Compte.Split(' ')[0])
        .OrderBy(g => int.Parse(g.Key))
        .Select(g =>
        {
            var comptes = g.Select(e => e.Compte).Distinct().Count();
            var libelle = comptes == 1 ? g.First().Compte : $"{g.Key} ({comptes} auxiliaires)";
            return new TotalCompte(libelle, g.Where(e => e.Sens == 'D').Sum(e => e.Montant), g.Where(e => e.Sens == 'C').Sum(e => e.Montant));
        })];
}

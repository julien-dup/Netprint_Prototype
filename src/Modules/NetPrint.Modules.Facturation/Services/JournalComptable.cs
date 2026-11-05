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
    // societe : n° de la société de la session ; etats : pièce de chaque facture en comptabilité (absente si non fourni) ; les comptes
    // ne cumulent que les factures qui seront écrites (sans anomalie, non écartées)
    public static JournalPartiel Construire(IReadOnlyList<(EnteteEcritures Facture, PieceComptable Piece, int SocieteComptable)> factures,
        int societe, string nomSociete, bool regeneration, bool tronque,
        IReadOnlyDictionary<(int Numero, DateOnly Date), EtatEnComptabilite>? etats = null)
    {
        LigneJournal Ligne(EnteteEcritures f, PieceComptable p)
        {
            var etat = etats?.GetValueOrDefault((f.Numero, f.Date)) ?? EtatEnComptabilite.Absente;
            return LigneSimple(f, p) with { Etat = etat, Ecartee = Ecartee(etat, regeneration) };
        }

        var sections = factures
            .GroupBy(x => (x.SocieteComptable, x.Facture.Date.Year, x.Facture.Date.Month, x.Facture.Avoir))
            .OrderBy(g => g.Key.SocieteComptable).ThenBy(g => g.Key.Year).ThenBy(g => g.Key.Month).ThenBy(g => g.Key.Avoir)
            .Select(g =>
            {
                var lignes = g.OrderBy(x => x.Facture.Date).ThenBy(x => x.Facture.Numero).Select(x => Ligne(x.Facture, x.Piece)).ToList();
                return new SectionJournal(g.Key.SocieteComptable, g.Key.SocieteComptable != societe, g.Key.Year, g.Key.Month, g.Key.Avoir, lignes,
                    Totaux(lignes), Comptes(Comptabilisables(lignes)));
            })
            .ToList();
        var parSociete = sections.GroupBy(s => s.SocieteComptable).ToList();
        var comptes = parSociete.SelectMany(g => Comptes(Comptabilisables(g.SelectMany(s => s.Lignes)))
            .Select(c => parSociete.Count > 1 ? c with { Compte = $"Société {g.Key} · {c.Compte}" } : c)).ToList();
        return new JournalPartiel([], sections, comptes, tronque, nomSociete, regeneration);
    }

    // Pièce déjà en comptabilité : intégrée, ou encore dans le sas hors regénération (la regénération la remplace)
    public static bool Ecartee(EtatEnComptabilite etat, bool regeneration) =>
        etat == EtatEnComptabilite.Integree || etat == EtatEnComptabilite.DansLeSas && !regeneration;

    private static IEnumerable<EcritureJournal> Comptabilisables(IEnumerable<LigneJournal> lignes) =>
        lignes.Where(l => l.Anomalies.Count == 0 && !l.Ecartee).SelectMany(l => l.Ecritures);

    // TTC : montant de l'écriture client, celui qui partira en comptabilité
    private static LigneJournal LigneSimple(EnteteEcritures f, PieceComptable p) => new(f.Numero, f.Date, f.Avoir, f.Client.ToString(), f.Nom.Trim(),
        f.Ht, f.PortTaxable, f.PortExonere, f.Escompte, f.Ht - f.Escompte + f.PortTaxable, f.Tva,
        p.Ecritures.First(e => e.Nature == NatureEcriture.Client).Montant, p.Journal, p.Piece,
        [.. p.Ecritures.Select(e => new EcritureJournal(e.Compte.ToString(), e.Compte.General, e.Nature.ToString(), e.Sens, e.Montant))], p.Anomalies);

    private static TotauxJournal Totaux(IReadOnlyList<LigneJournal> l) => new(l.Count, l.Sum(x => x.Ht), l.Sum(x => x.PortTaxable),
        l.Sum(x => x.PortExonere), l.Sum(x => x.Escompte), l.Sum(x => x.Base), l.Sum(x => x.Tva), l.Sum(x => x.Ttc));

    // Comptes par n° général : les auxiliaires (comptes clients) sont regroupés sous leur général, pour que le récapitulatif montre
    // d'abord les comptes de ventes, de TVA et d'escompte à vérifier
    private static List<TotalCompte> Comptes(IEnumerable<EcritureJournal> ecritures) => [.. ecritures
        .GroupBy(e => e.General)
        .OrderBy(g => g.Key)
        .Select(g =>
        {
            var comptes = g.Select(e => e.Compte).Distinct().Count();
            var libelle = comptes == 1 ? g.First().Compte : $"{g.Key} ({comptes} comptes)";
            return new TotalCompte(libelle, g.Where(e => e.Sens == 'D').Sum(e => e.Montant), g.Where(e => e.Sens == 'C').Sum(e => e.Montant));
        })];
}

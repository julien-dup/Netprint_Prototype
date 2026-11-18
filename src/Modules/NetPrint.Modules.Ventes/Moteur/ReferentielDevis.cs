using System.Collections.Concurrent;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Référentiel de calcul des devis d'UNE société : les 14 caches que Devis2017 chargeait au démarrage
// (AppService.LoadContext) dans des classes statiques (ParametrageDevisRepository, MachineRepository,
// MatiereRepository, SousTraitanceRepository, SupportRepository, SocieteDB).
// Ici, un objet par société, chargé par Donnees/ReferentielDevisDb2 et gardé en cache par Services/ReferentielsDevis.
// Les méthodes Get… reprennent celles des repositories Devis2017 (mêmes noms, même comportement) pour que le
// moteur (lot S2) se porte sans réécriture : « ParametrageDevisRepository.GetRegle(x) » devient « referentiel.GetRegle(x) ».
// Objet partagé entre les utilisateurs d'une société : lecture seule une fois chargé.
// =====================================================================
public sealed class ReferentielDevis
{
    public ReferentielDevis(int societe) => Societe = societe;

    public int Societe { get; }
    public DateTime ChargeLe { get; internal set; } = DateTime.Now;

    // ---------- ParametrageDevisRepository ----------
    public ParametresGeneraux Parametre { get; internal set; } = new();
    public List<UniteVente> UnitesVente { get; internal set; } = [];
    public List<TypeProduit> TypesProduit { get; internal set; } = [];
    public List<RegleCalcul> ReglesCalcul { get; internal set; } = [];
    public List<Rubrique> Rubriques { get; internal set; } = [];
    public List<RubriqueImpression> RubriquesImpression { get; internal set; } = [];
    public List<TableauCalcul> TableauxCalcul { get; internal set; } = [];
    public List<TableauRubrique> TableauxRubriques { get; internal set; } = [];
    public List<ControleInterRubriques> ControlesInterRubriques { get; internal set; } = [];   // DEV075E (lot S3c-2)

    // ---------- SupportRepository, MachineRepository, MatiereRepository, SousTraitanceRepository, SocieteDB ----------
    public List<SousSorte> SousSortes { get; internal set; } = [];
    public List<MachineImpression> MachinesImpression { get; internal set; } = [];
    public List<OperationMachine> OperationsMachines { get; internal set; } = [];
    public List<Matiere> Matieres { get; internal set; } = [];
    public List<OperationSousTraitance> OperationsSousTraitance { get; internal set; } = [];
    // Lot sous-traitance : fournisseurs actifs (B500F), pour une sous-traitance non codée (opération 999)
    public List<Fournisseur> FournisseursSousTraitance { get; internal set; } = [];
    public string Sop13 { get; internal set; } = "";

    // ---------- Lot S5f : méthodes de pied B (DEV041F, majoration quantité juste) et C (F500F, clé + zone brute) ----------
    public List<CoefficientsQuantite> CoefficientsQuantite { get; internal set; } = [];
    public List<(string Cle, string Donnees)> TranchesMethodeC { get; internal set; } = [];

    // ---------- Types de pli (lot S3c-9) : AA0001, paramètres d'imposition du format ouvert (SPFMOU) ----------
    public List<PliImposition> Plis { get; internal set; } = [];

    public PliImposition? GetPli(string pli, int pages, string orientation) =>
        Plis.FirstOrDefault(p => p.Pli == pli.Trim() && p.Pages == pages && p.Orientation == orientation.Trim());

    // Liste de choix de l'écran : un type de pli par code, avec le libellé de sa première ligne
    public IReadOnlyList<(string Code, string Libelle)> TypesPli =>
        [.. Plis.GroupBy(p => p.Pli).OrderBy(g => g.Key).Select(g => (g.Key, $"{g.Key} — {g.First().Libelle}"))];

    // ---------- Port des livraisons (lot S3b-1) : B300F, B400F, B200F, AA0007.SOP12, AA000Y.PGPRTR ----------
    public ReferentielPort Port { get; internal set; } = ReferentielPort.Vide;

    // AA000Y.PGPRTR, 5e caractère (PGMETHG, '2' sans paramètre) : '2' = gâche fixe par groupe de l'impression en feuille
    // diminuée des groupes de retiration (MULGACFIX de DEV100)
    public bool RetirationDeduiteDeLaGache { get; internal set; } = true;

    // ---------- En-tête (lot S3b-2) : représentants B000L1, fabricants AI00L2, normes NOR010F ----------
    public ReferentielEntete Entete { get; internal set; } = ReferentielEntete.Vide;

    public string? NomSociete => Parametre?.NomSociete;

    // ---------- Anomalies (ex-Trace.TraceError de Devis2017) : chargement incomplet, référence introuvable ----------
    private const int MaxAnomalies = 500;
    private readonly ConcurrentQueue<string> _anomalies = new();

    public IReadOnlyCollection<string> Anomalies => _anomalies;

    internal void Anomalie(string message)
    {
        _anomalies.Enqueue(message);
        while (_anomalies.Count > MaxAnomalies) _anomalies.TryDequeue(out _);
    }

    // « Single » de Devis2017 dans un try / catch : l'élément s'il est unique, sinon null (absent ou en double)
    private static T? Seul<T>(IEnumerable<T> source) where T : class
    {
        var deux = source.Take(2).ToList();
        return deux.Count == 1 ? deux[0] : null;
    }

    // =====================================================================
    // Accès (ex-méthodes statiques des repositories Devis2017)
    // =====================================================================
    public RegleCalcul? GetRegle(string? code) => ReglesCalcul.SingleOrDefault(e => e.Id == code);

    public TypeProduit? GetTypeProduit(string type, string cat) =>
        TypesProduit.FirstOrDefault(e => e.Id == type && e.categorie == cat)
        ?? TypesProduit.FirstOrDefault(e => e.Id == type && e.categorie == string.Empty);

    public Rubrique? GetRubrique(int code)
    {
        var r = Seul(Rubriques.Where(e => e.Id == code));
        if (r is null) Anomalie($"Rubrique {code} non trouvée");
        return r;
    }

    public UniteVente? GetUniteVente(string code)
    {
        var u = Seul(UnitesVente.Where(e => e.Id == code));
        if (u is null) Anomalie($"Unité de vente {code} non trouvée");
        return u;
    }

    // Lot S5h (TABMAC) : tableaux d'une règle et d'une référence exactes, dans l'ordre TMSEQ ; premier (CHAIN)
    public List<TableauCalcul> TableauxCalculDe(string regle, string reference) =>
        [.. TableauxCalcul.Where(e => e.regle != null && e.regle.Id == regle && e.reference == reference).OrderBy(e => e.Sequence)];

    public TableauCalcul? PremierTableauCalcul(string regle, string reference) => TableauxCalculDe(regle, reference).FirstOrDefault();

    public List<TableauCalcul>? GetTableauCalcul(string? regle, string? reference)
    {
        if (string.IsNullOrEmpty(regle) || string.IsNullOrEmpty(reference)) return null;
        var tableaux = TableauxCalcul.Where(e => e.regle != null && e.regle.Id == regle && e.reference == reference).ToList();
        if (tableaux.Count > 0) return tableaux;
        // Tableau générique pour les lignes « Opération » (Devis2017 : *** / QTE / CAD / DIV)
        if (GetRegle(regle)?.TypeLigne == "O" && reference.Length >= 6)
        {
            var section = reference[..3];
            var operation = reference.Substring(3, 3);
            return TableauxCalcul.Where(e => e.regle != null && e.regle.Id == regle &&
                (e.reference == section + "QTE" || e.reference == section + "CAD" || e.reference == section + "DIV"
                 || e.reference == section + "***" || e.reference == "***" + operation)).ToList();
        }
        Anomalie($"Tableau de calcul {regle} {reference} non trouvé");
        return null;
    }

    public List<TableauCalcul>? GetTableauxCalculPourGache(string reference) =>
        TableauxCalcul.Where(e => e.reference != null && e.reference.Length >= 3 && e.reference[..3] == reference)
            .OrderBy(e => e.reference).ToList();

    public List<Rubrique> GetRubriquesByProcess(string opeProcess) =>
        Rubriques.Where(r => r.OperationProcess == opeProcess).ToList();

    public Rubrique[] GetRubriquesByProcessAsArray(string opeProcess) =>
        Rubriques.Where(r => r.OperationProcess == opeProcess).ToArray();

    // Recherche du plus précis au plus général (catégorie et machine renseignées, puis l'une, puis aucune).
    // Devis2017 levait une exception si rien n'était trouvé au dernier niveau ; ici null.
    public TableauRubrique? GetTableauRubrique(string typeProduit, string cat, string machine, string typTab)
    {
        TableauRubrique? Un(string c, string m)
        {
            var t = TableauxRubriques.Where(e => e.typeProduit == typeProduit && e.catégorie == c && e.machine == m && e.typeTableau == typTab)
                .Take(2).ToList();
            return t.Count == 1 ? t[0] : null;
        }
        return Un(cat, machine) ?? Un(string.Empty, machine) ?? Un(cat, string.Empty) ?? Un(string.Empty, string.Empty);
    }

    // Rubrique C50002 (SPDFAB) : couleurs exactes ; sinon, si plus d'un passage (CALPAS), la rubrique « > » ;
    // sinon le cas général « ** » (lot S3c-5 : rubrique « > »)
    public RubriqueImpression? GetRubriqueImpression(string codeMachine, int recto, int verso, int basculee, int passages = 1)
    {
        var exacte = RubriquesImpression.Where(e => e.machine?.Id == codeMachine && !e.CasGeneral && !e.MultiPassage
                                                    && e.CouleursRecto == recto
                                                    && e.CouleursVerso == verso && e.CouleursBasculees == basculee).Take(2).ToList();
        if (exacte.Count == 1) return exacte[0];
        if (passages > 1)
        {
            var multi = RubriquesImpression.Where(e => e.machine?.Id == codeMachine && e.MultiPassage).Take(2).ToList();
            if (multi.Count == 1) return multi[0];
        }
        var generale = RubriquesImpression.Where(e => e.machine?.Id == codeMachine && e.CasGeneral).Take(2).ToList();
        return generale.Count == 1 ? generale[0] : null;
    }

    public SousSorte? GetSousSorte(string codeSorte, string codeSousSorte) =>
        Seul(SousSortes.Where(e => e.code == codeSousSorte && e.sorte.code == codeSorte));

    public List<SousSorte> GetSousSortesBySorte(string codeSorte) =>
        SousSortes.Where(e => e.sorte.code == codeSorte).ToList();

    // Machine inconnue : objet « Non Trouvée » (comportement Devis2017), jamais null
    public MachineImpression GetMachineImpression(string code)
    {
        var m = Seul(MachinesImpression.Where(e => e.Id == code));
        if (m is not null) return m;
        Anomalie($"Machine {code} non trouvée");
        return new MachineImpression { Id = "---", Atelier = "1", Nom = "Non Trouvée", NomCourt = "INEXST", Type = TypeMachineImpression.plat };
    }

    public OperationMachine? GetOperationMachine(string section, int ope)
    {
        var o = Seul(OperationsMachines.Where(e => e.section.Id == section && e.Operation == ope));
        if (o is null) Anomalie($"Opération {section}{ope.ToString().PadLeft(3)} non trouvée");
        return o;
    }

    public OperationMachine? GetOperationMachine(string sectionOpe)
    {
        if (sectionOpe is { Length: >= 6 } && int.TryParse(sectionOpe.Substring(3, 3), out var ope))
            return GetOperationMachine(sectionOpe[..3], ope);
        Anomalie($"Opération {sectionOpe} non trouvée");
        return null;
    }

    // Matière active (les supprimées ne sont trouvées que pour les lignes enregistrées : GetMatiereDesLignes)
    public Matiere? GetMatiere(int code)
    {
        var m = Seul(Matieres.Where(e => e.Id == code && !e.Supprimee));
        if (m is null) Anomalie($"Matière {code} non trouvée");
        return m;
    }

    public Matiere? GetMatiere(string code)
    {
        if (int.TryParse(code, out var c)) return GetMatiere(c);
        Anomalie($"Matière {code} non trouvée");
        return null;
    }

    // Matière d'une ligne enregistrée : active, sinon supprimée (C000F.GTAG = '*') pour calculer comme DEV100 les devis
    // qui l'utilisent encore ; la ligne garde son prix et son coefficient (DDPXFP, DDCOEF)
    public Matiere? GetMatiereDesLignes(string code)
    {
        if (!int.TryParse(code, out var c)) return GetMatiere(code);
        return Matieres.Any(e => e.Id == c && !e.Supprimee) ? GetMatiere(c) : Seul(Matieres.Where(e => e.Id == c)) ?? GetMatiere(c);
    }

    // Matière que l'on peut saisir (code de matière d'une réponse) : active ; sans anomalie de calcul
    public Matiere? MatiereSaisissable(int code) => Matieres.Where(e => e.Id == code && !e.Supprimee).Take(2).Count() == 1
        ? Matieres.First(e => e.Id == code && !e.Supprimee) : null;

    public List<Matiere> GetMatieresByCodeRecherche(string codeRecherche) =>
        Matieres.Where(e => e.CodeRecherche == codeRecherche && !e.Supprimee).ToList();

    public OperationSousTraitance? GetOperationSousTraitance(int fournisseur, int ope)
    {
        var o = Seul(OperationsSousTraitance.Where(e => e.fournisseur.Id == fournisseur && e.Operation == ope));
        if (o is null) Anomalie($"Opération de sous-traitance {fournisseur}{ope.ToString().PadLeft(3)} non trouvée");
        return o;
    }

    public OperationSousTraitance? GetOperationSousTraitance(string fournisseurOpe)
    {
        if (fournisseurOpe is { Length: >= 6 }
            && int.TryParse(fournisseurOpe[..3], out var frn) && int.TryParse(fournisseurOpe.Substring(3, 3), out var ope))
            return GetOperationSousTraitance(frn, ope);
        Anomalie($"Opération de sous-traitance {fournisseurOpe} incorrecte");
        return null;
    }
}

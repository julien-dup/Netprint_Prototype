using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Traiter un appel EDI à la main (reprise de FEN_TraitementNonCouvert, modes 1, 2 et 4 ; fiche TableauBordEDI §2.2, §3.2 à
// §3.4). Pour une ligne EDI sur contrat : un bloc par OF de l'article et commande « à la demande » qu'il sert (stock du lot,
// lignes ouvertes, reste à fabriquer, cumul) ; l'assistante répond par bloc, jusqu'à 5 réponses (quantité + date, règle
// métier). Chaque réponse crée, modifie ou supprime un appel par le moteur des appels, canal EDI.
// Décisions de David (24/11) et écarts avec le WinDev :
//   - modification EN PLACE (même n° de ligne, événements PREP gardés) ; le WinDev supprimait puis recréait l'appel ;
//   - contrôles de NEG300NAV (jour non travaillé, jours de livraison du client, date passée) en avertissements à accepter,
//     au lieu du forçage total (FRCCTR = 'OOOOO') ;
//   - adresse de l'appel = n° d'adresse de l'EDI (EDNUMA) ; date d'appel client = date de la commande EDI (le WinDev mettait
//     la date de livraison) ;
//   - suppression d'un appel : toujours confirmée ;
//   - toutes les réponses sont contrôlées (moteur compris) avant d'écrire la première ; chaque appel est écrit avec son lien
//     EDI105 dans la même transaction (plus d'appel sans lien ni de lien sans appel) ; le statut EDI100 est écrit à la fin ;
//   - commandes du client de la ligne EDI seulement, indice de l'article comparé.
// =====================================================================
public interface ITraitementAppelsEdi
{
    // null si la ligne EDI n'existe pas ou n'est pas accessible ; Refus renseigné si elle ne se traite pas ici
    Task<TraitementAppelEdi?> PreparerAsync(long id, CancellationToken ct = default);

    // SaisieInvalideException : réponses incorrectes, ou avertissements à accepter (Forcable, codes dans Zone, à ajouter à
    // AvertissementsAcceptes) ; RegleMetierException : ligne qui ne se traite plus
    Task<ResultatTraitementEdi> EnregistrerAsync(long id, SaisieTraitementEdi saisie, CancellationToken ct = default);

    // Analyse automatique (bouton Analyse du WinDev) des lignes EDI données, pour l'assistante : une ligne après l'autre, résultat
    // ligne par ligne ; une ligne qui ne passe pas (avertissement, refus) n'écrit rien et reste à traiter à la main
    Task<IReadOnlyList<ResultatAnalyseEdi>> AnalyserAsync(string assistante, IReadOnlyList<long> ids, CancellationToken ct = default);

    // « Prix incorrect » recalculé après un changement du prix d'une ligne « à la demande » (lot 7) : prix des lignes rattachées
    // (EDI105, appels ou lignes saisies ailleurs) comparés au prix EDI ; EDERRPX et mention de la réponse mis à jour, statut inchangé.
    // null : rien à comparer (aucun appel rattaché) ; RegleMetierException : ligne modifiée entre-temps
    Task<bool?> ControlerPrixAsync(long id, CancellationToken ct = default);
}

public sealed record ResultatAnalyseEdi(long Id, string Commande, string Poste, string Article, bool Traitee, string Message);

public enum ModeTraitementEdi { Reponse, Suppression }

// TnumEdi : TNUM de l'unité du prix EDI (« Prix incorrect ») ; Modifiable : droit de modifier les commandes (événements PREP)
public sealed record TraitementAppelEdi(LigneEdi Ligne, ModeTraitementEdi Mode, string? Refus, IReadOnlyList<BlocAppelEdi> Blocs,
    IReadOnlyList<ReponseEdi> AutresAppels, long TnumEdi = 0, bool Modifiable = false)
{
    // Blocs et appels rattachés tels qu'affichés : renvoyée avec la saisie, l'enregistrement est refusé si la situation a changé
    // entre-temps (OF soldé, appel rattaché ou modifié par un autre poste)
    public string Empreinte => string.Join("|", Blocs.Select(b => $"{b.Cle}:{string.Join(",", b.Reponses.Select(Cle))}"))
        + "#" + string.Join(",", AutresAppels.Select(Cle));

    private static string Cle(ReponseEdi r) =>
        $"{r.Commande.Numero}/{r.Commande.Cle}/{r.NumeroLigne}/{r.Quantite}/{r.Date:yyyyMMdd}/{r.Livree}/{r.Soldee}/{r.Opr}";
}

// Cle : identifiant du bloc dans la saisie ; Reponses : appels déjà rattachés à la ligne EDI sur la ligne « à la demande » du bloc ;
// PrixDifferent : prix de la ligne « à la demande » différent du prix EDI (PrixEdi.Different)
public sealed record BlocAppelEdi(string Cle, int Of, string CleOf, CleCommande Commande, int LigneDemande, string Client, decimal Prix,
    string Unite, long Stock, long Surplus, IReadOnlyList<MouvementBlocEdi> Mouvements, IReadOnlyList<ReponseEdi> Reponses,
    bool PrixDifferent = false)
{
    public string LibelleOf => $"{Of:00000}/{CleOf}";
}

// Ligne de commande ouverte (quantité négative : reste à livrer) ou reste à fabriquer de l'OF (positive) ; Cumul : stock après
// Affectation : quantité d'un autre lot affectée à la commande du bloc (LATYPE = 'S', articles AOPT8)
public sealed record MouvementBlocEdi(DateOnly? Date, string Libelle, int Ligne, long Quantite, long Cumul, bool AppelDeLaLigneEdi,
    bool Affectation = false);

// Appel rattaché : modifiable s'il n'est ni soldé, ni livré, ni dans un OPR non livré, et s'il a été créé par le tableau de
// bord (une ligne saisie ailleurs puis seulement rattachée, lot 6, se modifie là où elle a été saisie)
public sealed record ReponseEdi(CleCommande Commande, int NumeroLigne, long Quantite, DateOnly? Date, long Livree, bool Soldee, int Opr,
    bool CreeParEdi = true)
{
    public bool Modifiable => CreeParEdi && !Soldee && Livree == 0 && Opr == 0;
}

public sealed class SaisieTraitementEdi
{
    public string Empreinte { get; set; } = "";   // TraitementAppelEdi.Empreinte de la préparation affichée
    public List<SaisieBlocEdi> Blocs { get; set; } = [];
    public string Reponse { get; set; } = "";
    public bool AvecEcart { get; set; }
    public HashSet<string> AvertissementsAcceptes { get; set; } = [];
}

public sealed class SaisieBlocEdi
{
    public string Cle { get; set; } = "";
    public List<SaisieReponseEdi> Reponses { get; set; } = [];
}

// NumeroLigne = 0 : nouvelle réponse ; quantité vide ou 0 sur un appel existant : suppression
public sealed class SaisieReponseEdi
{
    public int NumeroLigne { get; set; }
    public int? Quantite { get; set; }
    public DateOnly? Date { get; set; }
}

public sealed record ResultatTraitementEdi(int Crees, int Modifies, int Supprimes, string Statut);

public static class AvertissementsEdi
{
    // Lignes que l'Analyse automatique prend : appels de nouvelle commande en attente ou non couverts, de l'assistante
    public static bool Analysable(LigneEdi l, string assistante) =>
        l.Statut is "AT" or "NC" && l.EstAppel && l.TypeMessage == "1" && l.Assistante != "" &&
        string.Equals(l.Assistante, assistante.Trim(), StringComparison.OrdinalIgnoreCase);

    public const string Emballage = "edi-emballage";
    public const string Suppression = "edi-suppression";
    public const int ReponsesParBloc = 5;   // règle métier (David, 24/11), rarement atteinte
}

internal sealed class TraitementAppelsEdiService(TableauBordEdiDb2 tableau, TraitementAppelsEdiDb2 donnees, SaisieLignesService lignes,
    ISourceCommandes commandes, IUtilisateurCourant utilisateur) : ITraitementAppelsEdi
{
    public async Task<TraitementAppelEdi?> PreparerAsync(long id, CancellationToken ct = default)
    {
        var (prep, _, _) = await PreparerAvecAdresseAsync(id, ct);
        return prep;
    }

    // NonRattachees : lignes du client au n° d'appel « commande-poste » rattachées à aucune ligne EDI (appels saisis ailleurs)
    // complet : affectations (articles AOPT8) et droit de modifier ; l'Analyse s'en passe (elle laisse les articles AOPT8)
    private async Task<(TraitementAppelEdi? Prep, int Adresse, int NonRattachees)> PreparerAvecAdresseAsync(long id, CancellationToken ct,
        bool complet = true)
    {
        var u = await utilisateur.ExigerAsync();
        var impose = await commandes.RepresentantImposeAsync(u.Societe, u.Profil, ct);
        if (await tableau.LireAsync(u.Societe, id, impose, ct) is not { } fiche) return (null, 0, 0);
        var l = fiche.Ligne;
        var mode = l.TypeMessage == "3" ? ModeTraitementEdi.Suppression : ModeTraitementEdi.Reponse;
        if (Refus(l) is { } refus) return (new(l, mode, refus, [], []), 0, fiche.NonRattachees.Count);

        var (depots, surplus) = await donnees.DepotsAsync(u.Societe, ct);
        var (blocs, mouvements) = await donnees.LireBlocsAsync(u.Societe, l.CompteGeneral, l.CompteClient, l.Article, l.Indice, depots, surplus, ct);
        var liens = await donnees.LiensAsync(u.Societe, id, ct);
        var tnumEdi = l.UnitePrix != "" ? await donnees.TnumAsync(u.Societe, l.UnitePrix, ct) : 0;
        // Articles à traiter à la main (AOPT8) : affectations LATYPE = 'S' entre les blocs
        var affectations = complet && blocs.Count > 0 && await donnees.TraitementManuelAsync(u.Societe, l.Article, l.Indice, ct)
            ? await donnees.AffectationsAsync(u.Societe, l.Article, l.Indice, surplus, ct) : [];
        var modifiable = complet && ConsultationCommandesService.Droits(await commandes.OptionsProgrammeAsync(ConsultationCommandesService.ProgrammeDroits, u.Profil, ct)).Modifier;
        return (Composer(l, mode, blocs, mouvements, liens, tnumEdi, affectations, DateOnly.FromDateTime(DateTime.Today)) with { Modifiable = modifiable },
            fiche.NumeroAdresse, fiche.NonRattachees.Count);
    }

    internal static string? Refus(LigneEdi l) => l switch
    {
        { EstAppel: false } => "Commande ferme : elle se rattache à des lignes existantes, sans créer d'appel (traitement à venir).",
        { Statut: "SU" } => "Cette ligne EDI est supprimée.",
        { CompteClient: 0 } => "Client non trouvé : la ligne EDI doit d'abord être rafraîchie.",
        { Article: "" } => "Article non trouvé (nouvelle référence) : la ligne EDI doit d'abord être rafraîchie.",
        { Livraison: LivraisonEdi.Livree } => "Cet appel est entièrement livré : il ne se modifie plus.",
        _ => null,
    };

    // Blocs avec leurs mouvements triés par date (reste à fabriquer avant les lignes du même jour, comme le WinDev) et le cumul
    // depuis le stock du lot ; appels rattachés répartis dans le premier bloc de leur ligne « à la demande »
    internal static TraitementAppelEdi Composer(LigneEdi l, ModeTraitementEdi mode, IReadOnlyList<BlocEdiBrut> blocs,
        IReadOnlyList<MouvementEdiBrut> mouvements, IReadOnlyList<LienEdiBrut> liens, long tnumEdi = 0,
        IReadOnlyList<AffectationEdiBrut>? affectations = null, DateOnly? aujourdhui = null)
    {
        var restants = liens.ToList();
        var resultat = new List<BlocAppelEdi>();
        var appelsEdi = liens.Select(x => (x.Commande, x.Cle, x.Ligne)).ToHashSet();
        var (stocks, surplus, affectees) = Affecter(blocs, affectations ?? []);
        for (var i = 0; i < blocs.Count; i++)
        {
            var b = blocs[i] with { Stock = stocks[i], Surplus = surplus[i] };
            var cumul = b.Stock;
            // Ordre : date, puis reste à fabriquer, lignes de commande, affectation (insérée après les mouvements du jour)
            var bruts = mouvements
                .Where(m => m.Of == b.Of && m.CleOf == b.CleOf
                            && (m.Commande == 0 || (m.Commande == b.Commande && m.CleCommande == b.CleCommande)))
                .Select(m => (m.Date, Ordre: m.Commande == 0 ? 0 : 1, m.Ligne, Quantite: m.Commande == 0 ? m.Quantite : -m.Quantite,
                    Libelle: m.Commande == 0 ? "Fabrication en cours" : m.NumeroAppel != "" ? m.NumeroAppel : "Commande client",
                    Appel: appelsEdi.Contains((m.Commande, m.CleCommande, m.Ligne))))
                .ToList();
            if (affectees[i] != 0) bruts.Add((aujourdhui ?? DateOnly.FromDateTime(DateTime.Today), 2, 0, affectees[i], "Affectation", false));
            var lignesBloc = bruts
                .OrderBy(m => m.Date ?? DateOnly.MinValue).ThenBy(m => m.Ordre).ThenBy(m => m.Ligne)
                .Select(m =>
                {
                    cumul += m.Quantite;
                    return new MouvementBlocEdi(m.Date, m.Libelle, m.Ligne, m.Quantite, cumul, m.Appel, m.Ordre == 2);
                }).ToList();
            var cle = new CleCommande(b.Commande, b.CleCommande);
            var reponses = restants.Where(x => x.Commande == b.Commande && x.Cle == b.CleCommande && x.LigneDemande == b.LigneDemande).ToList();
            restants.RemoveAll(reponses.Contains);
            resultat.Add(new($"{b.Of}/{b.CleOf}/{b.Commande}/{b.CleCommande}/{b.LigneDemande}", b.Of, b.CleOf, cle, b.LigneDemande, b.Client,
                b.Prix, b.Unite, b.Stock, b.Surplus, lignesBloc, [.. reponses.Select(Reponse)],
                PrixEdi.Different(l.Prix, l.UnitePrix, tnumEdi, b.Prix, b.Unite, b.Tnum)));
        }
        return new(l, mode, null, resultat, [.. restants.Select(Reponse)], tnumEdi);
    }

    // Affectations LATYPE = 'S' d'un article AOPT8 = 'O' (FEN_TraitementNonCouvert :2552-2757) : une affectation sans commande
    // destinataire, sans lot en stock ou dont la commande n'a pas de ligne « à la demande » de l'article est ignorée ; sinon sa
    // quantité quitte le stock du premier bloc de l'OF source (le surplus d'abord, dans la limite du surplus restant du lot) et
    // entre, cumulée par commande, dans le premier bloc de la commande destinataire si elle est affichée (ligne « Affectation » du
    // jour). ÉCARTS : une commande destinataire d'un autre client (non affichée ici) retire quand même le stock de la source ; le
    // surplus d'un lot n'est décompté qu'une fois pour plusieurs affectations (le WinDev le retirait à chacune)
    internal static (long[] Stocks, long[] Surplus, long[] Affectees) Affecter(IReadOnlyList<BlocEdiBrut> blocs, IReadOnlyList<AffectationEdiBrut> affectations)
    {
        var stocks = blocs.Select(b => b.Stock).ToArray();
        var surplus = blocs.Select(b => b.Surplus).ToArray();
        var affectees = new long[blocs.Count];
        var surplusLots = new Dictionary<(int, string), long>();
        var liste = blocs.ToList();
        foreach (var a in affectations)
        {
            if (a.Commande == 0 || a.CleCommande.Trim() == "" || (a.LotSurplus == 0 && a.LotNormal == 0) || !a.DestinationValide) continue;
            var source = liste.FindIndex(b => b.Of == a.Of && b.CleOf == a.CleOf);
            if (source >= 0)
            {
                var restant = surplusLots.TryGetValue((a.Of, a.CleOf), out var r) ? r : a.LotSurplus;
                var pris = Math.Max(0, Math.Min(restant, a.Quantite));
                surplusLots[(a.Of, a.CleOf)] = restant - pris;
                surplus[source] -= pris;
                stocks[source] -= a.Quantite;
            }
            var destination = liste.FindIndex(b => b.Commande == a.Commande && b.CleCommande == a.CleCommande);
            if (destination >= 0) affectees[destination] += a.Quantite;
        }
        return (stocks, surplus, affectees);
    }

    // « Prix incorrect » : une ligne rattachée (appel, qui porte le prix de sa ligne « à la demande », ou ligne saisie ailleurs)
    // a un prix différent du prix EDI ; c'est le prix réellement commandé qui compte (un appel qui n'a pas reçu le report d'un
    // nouveau prix, parce qu'il est facturé, soldé ou que le report a été refusé, reste signalé)
    internal static bool ErreurPrix(LigneEdi l, long tnumEdi, IEnumerable<LienEdiBrut> liens) =>
        liens.Any(x => PrixEdi.Different(l.Prix, l.UnitePrix, tnumEdi, x.Prix, x.Unite, x.Tnum));

    private static ReponseEdi Reponse(LienEdiBrut x) => new(new CleCommande(x.Commande, x.Cle), x.Ligne, x.Quantite, x.Date, x.Livree, x.Soldee, x.Opr, x.CreeParEdi);

    // ------------------------------------------------------------------
    internal enum TypeOperation { Creer, Modifier, Supprimer }

    // Ancienne : quantité de l'appel avant l'opération (modification, suppression)
    internal sealed record OperationEdi(TypeOperation Type, BlocAppelEdi? Bloc, CleCommande Commande, int NumeroLigne, int Quantite,
        DateOnly? Date, string Libelle, long Ancienne = 0);

    // Réponses comparées aux appels existants : opérations à faire, erreurs bloquantes, avertissements (FEN_TraitementNonCouvert,
    // ControleCreation / ControleModification / ControleStock)
    internal static (List<OperationEdi> Operations, List<ErreurSaisie> Erreurs, List<ErreurSaisie> Avertissements) Planifier(
        TraitementAppelEdi t, SaisieTraitementEdi s)
    {
        var ops = new List<OperationEdi>();
        var erreurs = new List<ErreurSaisie>();
        var avert = new List<ErreurSaisie>();
        var emballage = t.Ligne.EmballagePar;

        if (t.Mode == ModeTraitementEdi.Suppression)
        {
            // Message de suppression : tous les appels encore modifiables partent ; les appels livrés restent rattachés
            foreach (var r in t.Blocs.SelectMany(b => b.Reponses).Concat(t.AutresAppels).Where(r => r.Modifiable))
                ops.Add(new(TypeOperation.Supprimer, null, r.Commande, r.NumeroLigne, 0, null, $"{r.Commande.Numero}/{r.Commande.Cle} ligne {r.NumeroLigne}", r.Quantite));
        }
        else
        {
            foreach (var b in t.Blocs)
            {
                var saisies = s.Blocs.FirstOrDefault(x => x.Cle == b.Cle)?.Reponses ?? [];
                var nom = $"OF {b.LibelleOf}, commande {b.Commande.Numero}/{b.Commande.Cle}";
                var actives = saisies.Where(r => r.NumeroLigne != 0 || r.Quantite is > 0 || r.Date is not null).ToList();
                if (actives.Count(r => r.Quantite is > 0) > AvertissementsEdi.ReponsesParBloc)
                    erreurs.Add(new("reponses", $"{nom} : {AvertissementsEdi.ReponsesParBloc} réponses au plus."));
                foreach (var r in actives)
                {
                    var existante = r.NumeroLigne == 0 ? null : b.Reponses.FirstOrDefault(x => x.NumeroLigne == r.NumeroLigne);
                    if (r.NumeroLigne != 0 && existante is null)
                    {
                        erreurs.Add(new("reponses", $"{nom} : l'appel ligne {r.NumeroLigne} n'est plus rattaché à cette ligne EDI."));
                        continue;
                    }
                    if (r.Quantite is > 0 && r.Date is null) erreurs.Add(new("date", $"{nom} : la date doit être renseignée."));
                    if (r.Quantite is not > 0 && r.Date is not null && existante is null) erreurs.Add(new("quantite", $"{nom} : la réponse doit être renseignée."));
                    // Emballage : seulement les quantités créées ou changées
                    var change = existante is null || (r.Quantite ?? 0) != existante.Quantite || (r.Quantite is > 0 && r.Date != existante.Date);
                    if (change && r.Quantite is > 0 && emballage > 0 && r.Quantite % emballage != 0 && !s.AvertissementsAcceptes.Contains(AvertissementsEdi.Emballage))
                        Ajouter(avert, AvertissementsEdi.Emballage, $"{nom} : la quantité {r.Quantite:N0} n'est pas un multiple de l'emballage de l'article ({emballage:N0}).");

                    if (existante is null)
                    {
                        if (r.Quantite is > 0 && r.Date is not null)
                            ops.Add(new(TypeOperation.Creer, b, b.Commande, 0, r.Quantite.Value, r.Date, nom));
                        continue;
                    }
                    if (!change) continue;
                    if (!existante.Modifiable)
                    {
                        erreurs.Add(new("reponses", $"{nom} : l'appel ligne {existante.NumeroLigne} est soldé, livré ou dans un OPR : il ne se modifie plus."));
                        continue;
                    }
                    ops.Add(r.Quantite is > 0
                        ? new(TypeOperation.Modifier, b, b.Commande, existante.NumeroLigne, r.Quantite.Value, r.Date, nom, existante.Quantite)
                        : new(TypeOperation.Supprimer, b, b.Commande, existante.NumeroLigne, 0, null, $"{nom} ligne {existante.NumeroLigne}", existante.Quantite));
                }
                // Un appel existant absent de la saisie est supprimé lui aussi
                foreach (var e in b.Reponses.Where(e => e.Modifiable && !saisies.Any(r => r.NumeroLigne == e.NumeroLigne)))
                    ops.Add(new(TypeOperation.Supprimer, b, b.Commande, e.NumeroLigne, 0, null, $"{nom} ligne {e.NumeroLigne}", e.Quantite));

                // Dates distinctes dans un bloc (le WinDev exigeait en plus l'ordre croissant des colonnes : ici, réponses triées)
                var dates = actives.Where(r => r.Quantite is > 0 && r.Date is not null).Select(r => r.Date).ToList();
                if (dates.Count != dates.Distinct().Count()) erreurs.Add(new("date", $"{nom} : les dates ne doivent pas être identiques."));

                if (ControleStock(b, actives) is { } jour)
                    erreurs.Add(new("stock", $"{nom} : quantité impossible, cela provoquerait un stock négatif au {jour:dd/MM/yyyy}."));
            }
            if (t.Blocs.Sum(b => b.Reponses.Count) == 0 && ops.Count == 0 && erreurs.Count == 0)
                erreurs.Add(new("reponses", t.Blocs.Count == 0
                    ? "Aucun OF de l'article ne sert une commande « à la demande » de ce client : l'appel ne peut pas être créé."
                    : "Au moins une réponse doit être saisie."));
            if (ops.Count > 0 && emballage == 0 && ops.Any(o => o.Type != TypeOperation.Supprimer))
                erreurs.Add(new("emballage", "L'emballage de l'article est égal à 0."));
        }

        var suppressions = ops.Where(o => o.Type == TypeOperation.Supprimer).ToList();
        if (suppressions.Count > 0 && !s.AvertissementsAcceptes.Contains(AvertissementsEdi.Suppression))
            Ajouter(avert, AvertissementsEdi.Suppression,
                $"Confirmez-vous la suppression de {(suppressions.Count > 1 ? $"{suppressions.Count} appels" : "l'appel")} ({string.Join(", ", suppressions.Select(o => o.Libelle))}) ?");
        return (ops, erreurs, avert);
    }

    // Avertissements regroupés par code : tous les messages d'un même code sont montrés, puisque l'accepter vaut pour toutes
    // les opérations
    private static void Ajouter(List<ErreurSaisie> liste, string code, string message)
    {
        var i = liste.FindIndex(a => a.Zone == code);
        if (i < 0) liste.Add(new(code, message));
        else if (!liste[i].Message.Split('\n').Contains(message)) liste[i] = liste[i] with { Message = $"{liste[i].Message}\n{message}" };
    }

    // Cumul chronologique du bloc (ControleStock du WinDev) avec les réponses saisies à la place des appels existants de la ligne
    // EDI : premier jour où le stock devient négatif et plus bas qu'avec les appels actuels (un déficit qui existe déjà sans
    // la réponse ne bloque pas) ; null si rien ne manque. Comme le WinDev, bloc par bloc : deux blocs du même OF (deux commandes
    // « à la demande ») sont contrôlés chacun avec le stock entier du lot.
    internal static DateOnly? ControleStock(BlocAppelEdi b, IReadOnlyList<SaisieReponseEdi> reponses)
    {
        var existants = b.Reponses.Select(r => r.NumeroLigne).ToHashSet();
        // Reste à fabriquer sans date : compté à la fin (prudent), une sortie sans date au début
        var autres = b.Mouvements.Where(m => !(m.Quantite < 0 && existants.Contains(m.Ligne) && m.AppelDeLaLigneEdi))
            .Select(m => (Date: m.Date ?? (m.Quantite > 0 ? DateOnly.MaxValue : DateOnly.MinValue), m.Quantite)).ToList();
        var actuels = b.Reponses.Where(r => !r.Soldee).Select(r => (Date: r.Date ?? DateOnly.MinValue, Quantite: -(r.Quantite - r.Livree)));
        // Appels non modifiables : comptés tels qu'ils sont, quoi que dise la saisie
        var figes = b.Reponses.Where(r => !r.Modifiable).Select(r => r.NumeroLigne).ToHashSet();
        var nouveaux = reponses.Where(r => r.Quantite is > 0 && r.Date is not null && !figes.Contains(r.NumeroLigne))
            .Select(r => (Date: r.Date!.Value, Quantite: -(long)r.Quantite!.Value))
            .Concat(b.Reponses.Where(r => !r.Modifiable && !r.Soldee).Select(r => (Date: r.Date ?? DateOnly.MinValue, Quantite: -(r.Quantite - r.Livree))));
        var jours = autres.Select(x => x.Date).Concat(actuels.Select(x => x.Date)).Concat(nouveaux.Select(x => x.Date)).Distinct().Order();
        foreach (var jour in jours)
        {
            var avant = b.Stock + autres.Where(x => x.Date <= jour).Sum(x => x.Quantite) + actuels.Where(x => x.Date <= jour).Sum(x => x.Quantite);
            var apres = b.Stock + autres.Where(x => x.Date <= jour).Sum(x => x.Quantite) + nouveaux.Where(x => x.Date <= jour).Sum(x => x.Quantite);
            if (apres < 0 && apres < avant) return jour;
        }
        return null;
    }

    // ------------------------------------------------------------------
    public async Task<ResultatTraitementEdi> EnregistrerAsync(long id, SaisieTraitementEdi saisie, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var (t, adresse, _) = await PreparerAvecAdresseAsync(id, ct);
        if (t is null) throw new RegleMetierException("Cette ligne EDI n'existe plus.");
        if (t.Refus is { } refus) throw new RegleMetierException(refus);

        if (saisie.Empreinte != t.Empreinte)
            throw new RegleMetierException("La situation a changé depuis l'affichage (OF, appels rattachés ou modifiés par un autre poste) : la réponse a été relue, vérifiez-la puis validez de nouveau.");
        await ExigerDroitAsync(u, ct);
        return await AppliquerAsync(u, id, t, adresse, saisie, null, ct);
    }

    private async Task ExigerDroitAsync(UtilisateurConnecte u, CancellationToken ct)
    {
        if (!ConsultationCommandesService.Droits(await commandes.OptionsProgrammeAsync(ConsultationCommandesService.ProgrammeDroits, u.Profil, ct)).Modifier)
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les commandes.");
    }

    // Réponses contrôlées puis écrites, statut EDI100 mis à jour ; statutSelon (Analyse) : statut, anomalie et « à fabriquer »
    // d'après la quantité rattachée, au lieu de la règle de la saisie
    private async Task<ResultatTraitementEdi> AppliquerAsync(UtilisateurConnecte u, long id, TraitementAppelEdi t, int adresse,
        SaisieTraitementEdi saisie, Func<long, (string Statut, string Anomalie, bool? AFabriquer)>? statutSelon, CancellationToken ct)
    {
        var (ops, erreurs, avertissements) = Planifier(t, saisie);
        // Réponse au client : la place de la mention « Prix incorrect » est réservée si elle risque d'être ajoutée (saisie à la main)
        var erreurPossible = t.Mode == ModeTraitementEdi.Reponse
                             && (t.Ligne.ErreurPrix || t.Blocs.Any(b => b.PrixDifferent && saisie.Blocs.Any(s => s.Cle == b.Cle && s.Reponses.Any(r => r.Quantite > 0))));
        if (statutSelon is null && PrixEdi.TropLongue(saisie.Reponse, erreurPossible))
            erreurs.Add(new("reponse", PrixEdi.MessageTropLongue(erreurPossible)));
        if (erreurs.Count > 0) throw new SaisieInvalideException(erreurs);
        if (avertissements.Count > 0) throw new SaisieInvalideException(avertissements) { Forcable = true };

        // 1er passage : chaque appel contrôlé par le moteur sans rien écrire ; tous les refus et avertissements ensemble
        foreach (var op in ops)
            try { await ExecuterAsync(u.Societe, id, t.Ligne, adresse, op, saisie.AvertissementsAcceptes, true, ct); }
            catch (SaisieInvalideException ex) when (ex.Forcable)
            {
                foreach (var e in ex.Erreurs) Ajouter(avertissements, e.Zone, $"{op.Libelle} : {e.Message}");
            }
            catch (SaisieInvalideException ex) { erreurs.AddRange(ex.Erreurs.Select(e => e with { Message = $"{op.Libelle} : {e.Message}" })); }
            catch (RegleMetierException ex) { erreurs.Add(new("appel", $"{op.Libelle} : {ex.Message}")); }
        // Reste à appeler de chaque ligne « à la demande » contrôlé sur l'ensemble des réponses (le moteur le contrôle appel par appel)
        if (!saisie.AvertissementsAcceptes.Contains(AvertissementsLigne.DepassementOrigine))
            foreach (var g in ops.Where(o => o.Bloc is not null).GroupBy(o => (o.Commande, o.Bloc!.LigneDemande)))
            {
                var delta = g.Sum(o => o.Type switch { TypeOperation.Creer => o.Quantite, TypeOperation.Modifier => o.Quantite - o.Ancienne, _ => -o.Ancienne });
                if (g.Count() < 2 || delta <= 0) continue;
                var reste = (await lignes.NouvelAsync(g.Key.Commande, g.Key.LigneDemande, ct)).ResteOrigine;
                if (delta > reste)
                    Ajouter(avertissements, AvertissementsLigne.DepassementOrigine,
                        $"Commande {g.Key.Commande.Numero}/{g.Key.Commande.Cle} : les réponses ({delta:N0}) dépassent le reste à appeler de la ligne à la demande {g.Key.LigneDemande} ({reste:N0}).");
            }
        if (erreurs.Count > 0) throw new SaisieInvalideException(erreurs);
        if (avertissements.Count > 0) throw new SaisieInvalideException(avertissements) { Forcable = true };

        // Analyse : la ligne ne doit pas avoir reçu d'appels depuis sa préparation (saisie à la main ou autre analyse en même temps)
        if (statutSelon is not null && (await donnees.LiensAsync(u.Societe, id, ct)).Count > 0)
            throw new RegleMetierException("Des appels ont été rattachés entre-temps (autre poste) : ligne ignorée.");

        // 2e passage : écriture, appel par appel avec son lien EDI105 ; les suppressions d'abord (elles rendent du reste à appeler).
        // Un échec au milieu (appel modifié entre-temps par un autre poste) laisse les appels déjà écrits avec leur lien : la ligne
        // EDI est mise à jour sur ce qui a été écrit et l'utilisateur est prévenu.
        var faites = 0;
        Exception? echec = null;
        foreach (var op in ops.OrderBy(o => o.Type == TypeOperation.Supprimer ? 0 : 1))
        {
            try { await ExecuterAsync(u.Societe, id, t.Ligne, adresse, op, saisie.AvertissementsAcceptes, false, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { echec = ex; break; }
            faites++;
        }

        // Statut EDI100 relu sur les appels rattachés après écriture
        var liens = await donnees.LiensAsync(u.Societe, id, ct);
        var total = liens.Sum(x => x.Quantite);
        var statut = t.Mode == ModeTraitementEdi.Suppression && echec is null ? "CM" : total == 0 ? "AT" : saisie.AvecEcart ? "VM" : "VA";
        var (anomalie, aFabriquer) = ("", (bool?)null);
        if (statutSelon is not null) (statut, anomalie, aFabriquer) = statutSelon(total);
        var reponse = PrixEdi.SansMention(saisie.Reponse);
        if (t.Mode == ModeTraitementEdi.Suppression && reponse == "") reponse = "Appel(s) NetPrint supprimé(s)";
        // « Prix incorrect » (FEN_TraitementNonCouvert :2267, Analyse :2574) : sur les lignes rattachées après écriture (ce qui
        // a vraiment été écrit) ; jamais pour une suppression ni sans appel (le WinDev écrivait alors 'N')
        var erreurPrix = t.Mode == ModeTraitementEdi.Reponse && total > 0 && ErreurPrix(t.Ligne, t.TnumEdi, liens);
        reponse = PrixEdi.Reponse(reponse, erreurPrix);
        if (echec is null || faites > 0)
            await donnees.MettreAJourAsync(u.Societe, id, statut, total, liens.Where(x => x.Date is not null).Min(x => x.Date), reponse,
                saisie.AvecEcart, ct, anomalie, aFabriquer, erreurPrix);
        if (echec is not null)
            throw new RegleMetierException($"Enregistrement interrompu après {faites} opération(s) sur {ops.Count} : {echec.Message}\nLa réponse a été relue : vérifiez-la.");
        return new(ops.Count(o => o.Type == TypeOperation.Creer), ops.Count(o => o.Type == TypeOperation.Modifier),
            ops.Count(o => o.Type == TypeOperation.Supprimer), statut);
    }

    // ------------------------------------------------------------------
    public async Task<bool?> ControlerPrixAsync(long id, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await ExigerDroitAsync(u, ct);
        var impose = await commandes.RepresentantImposeAsync(u.Societe, u.Profil, ct);
        if (await tableau.LireAsync(u.Societe, id, impose, ct) is not { Ligne: var l } || l.TypeMessage == "3" || l.Statut == "SU") return null;
        var liens = await donnees.LiensAsync(u.Societe, id, ct);
        if (liens.Count == 0) return null;
        var tnumEdi = l.UnitePrix != "" ? await donnees.TnumAsync(u.Societe, l.UnitePrix, ct) : 0;
        var erreur = ErreurPrix(l, tnumEdi, liens);
        var reponse = PrixEdi.Reponse(l.Reponse, erreur);
        if (erreur == l.ErreurPrix && reponse == l.Reponse.ReplaceLineEndings("\n").Trim()) return erreur;
        if (!await donnees.MarquerPrixAsync(u.Societe, id, erreur, reponse, l.Statut, l.ErreurPrix, ct))
            throw new RegleMetierException("La ligne EDI a été modifiée entre-temps (autre poste) : relisez-la.");
        return erreur;
    }

    // ------------------------------------------------------------------
    // Analyse automatique (BTN_Analyse, fiche §3.1). Écarts avec le WinDev (décisions de David du 24/11) :
    //   - date de livraison passée : prochain jour travaillé (D200F), et non demain ;
    //   - aucun forçage : un avertissement (jour de livraison du client, emballage, dépassement…) ou un refus laisse la ligne
    //     à traiter à la main, rien n'est écrit pour elle ;
    //   - une transaction par appel avec son lien EDI105, toutes les réponses de la ligne contrôlées avant la première ;
    //   - couverture partielle : la partie couverte est créée et la ligne reste « Non couvert », anomalie « Couvert
    //     partiellement », quantité répondue = quantité créée (le WinDev la validait avec la quantité demandée, Q7 à valider) ;
    //   - lignes qui ont déjà des appels rattachés : laissées au traitement à la main.
    public async Task<IReadOnlyList<ResultatAnalyseEdi>> AnalyserAsync(string assistante, IReadOnlyList<long> ids, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (assistante.Trim() == "") throw new RegleMetierException("Le code assistante doit être renseigné.");
        await ExigerDroitAsync(u, ct);
        var aujourdhui = DateOnly.FromDateTime(DateTime.Today);
        var resultats = new List<ResultatAnalyseEdi>();
        foreach (var id in ids)
        {
            ResultatAnalyseEdi? resultat;
            try { resultat = await AnalyserLigneAsync(u, assistante, id, aujourdhui, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Erreur technique : la ligne est signalée et l'analyse continue avec les suivantes
                resultat = new(id, "", "", "", false, $"Erreur technique, ligne à vérifier : {ex.Message}");
            }
            resultats.Add(resultat);
        }
        return resultats;
    }

    private async Task<ResultatAnalyseEdi> AnalyserLigneAsync(UtilisateurConnecte u, string assistante, long id, DateOnly aujourdhui,
        CancellationToken ct)
    {
        var (t, adresse, nonRattachees) = await PreparerAvecAdresseAsync(id, ct, complet: false);
        if (t is null) return new(id, "", "", "", false, "Ligne EDI introuvable ou inaccessible : ignorée.");
        var l = t.Ligne;
        ResultatAnalyseEdi R(bool ok, string message) => new(id, l.Commande, l.Poste, PageArticle(l), ok, message);
        if (!AvertissementsEdi.Analysable(l, assistante)) return R(false, "Déjà traitée ou modifiée par un autre poste : ignorée.");
        if (t.Refus is { } refus) return R(false, refus);
        if (await donnees.TraitementManuelAsync(u.Societe, l.Article, l.Indice, ct)) return R(false, "Article à traiter à la main (option 8 de l'article).");
        // Pas de doublon : appels déjà rattachés à une version du message, ou saisis ailleurs avec le n° d'appel
        if (t.Blocs.Any(b => b.Reponses.Count > 0) || t.AutresAppels.Count > 0 || l.LignesLiees > 0)
            return R(false, "Des appels sont déjà rattachés : à traiter à la main.");
        if (nonRattachees > 0)
            return R(false, $"{nonRattachees} ligne(s) de commande portent déjà le n° d'appel {l.NumeroAppel} : à rattacher à la main.");
        if (l.DateLivraison is not { } date) return R(false, "Date de livraison absente.");
        if (date < aujourdhui)
        {
            if (await donnees.ProchainJourTravailleAsync(u.Societe, aujourdhui, ct) is not { } prochain)
                return R(false, "Date de livraison passée et calendrier (D200F) absent : à traiter à la main.");
            date = prochain;
        }

        var repartition = Repartir(t, date, l.Quantite);
        if (repartition.Count == 0)
        {
            var anomalie = t.Blocs.Count == 0 ? "Non couvert ou ligne à la demande non créée" : "Non couvert";
            await donnees.MarquerNonCouvertAsync(u.Societe, id, anomalie, ct);
            return R(false, anomalie + ".");
        }
        var saisie = new SaisieTraitementEdi
        {
            Empreinte = t.Empreinte, Reponse = l.Reponse,
            Blocs = [.. repartition.Select(x => new SaisieBlocEdi { Cle = x.Bloc.Cle, Reponses = [new() { Quantite = x.Quantite, Date = date }] })],
        };
        try
        {
            var demande = l.Quantite;
            var r = await AppliquerAsync(u, id, t, adresse, saisie, total => total >= demande ? ("VA", "", false)
                : total == 0 ? ("NC", "Non couvert", true) : ("NC", "Couvert partiellement", true), ct);
            var cree = repartition.Sum(x => (long)x.Quantite);
            return R(true, $"{r.Crees} appel{(r.Crees > 1 ? "s" : "")} créé{(r.Crees > 1 ? "s" : "")} pour le {date:dd/MM/yyyy}"
                + (cree < demande ? $" : couvert partiellement ({cree:N0} sur {demande:N0})." : "."));
        }
        catch (SaisieInvalideException ex)
        {
            return R(false, "À traiter à la main : " + string.Join(" ", ex.Erreurs.Select(e => e.Message.Replace("\n", " "))));
        }
        catch (RegleMetierException ex)
        {
            return R(false, ex.Message.Replace("\n", " "));
        }
    }

    private static string PageArticle(LigneEdi l) => l.Indice != "" ? $"{l.Article} {l.Indice}" : l.Article;

    // Répartition de la quantité demandée sur les blocs, dans leur ordre (OF puis commande), comme l'Analyse du WinDev, mais
    // au disponible du LOT de l'OF (tous ses blocs) : stock du lot (dépôts surplus seulement pour la famille 01, comme le
    // WinDev), puis lignes ouvertes de toutes les commandes servies et reste à fabriquer, et disponible = plus bas cumul à partir
    // de la date de livraison (un creux avant la prochaine fabrication compte). Parts arrondies au multiple inférieur de
    // l'emballage quand la demande en est un. Une même ligne de commande servie par deux OF compte dans les deux lots (prudent).
    internal static List<(BlocAppelEdi Bloc, int Quantite)> Repartir(TraitementAppelEdi t, DateOnly date, long quantite)
    {
        var emballage = t.Ligne.EmballagePar;
        var arrondir = emballage > 0 && quantite % emballage == 0;
        var surplusCompte = t.Ligne.Famille == "01";
        var disponibles = new Dictionary<(int, string), long>();
        foreach (var lot in t.Blocs.GroupBy(b => (b.Of, b.CleOf)))
        {
            var premier = lot.First();
            var stock = premier.Stock - (surplusCompte ? 0 : premier.Surplus);
            // Reste à fabriquer de l'OF (le même dans chaque bloc) une fois, lignes de chaque commande
            var mouvements = premier.Mouvements.Where(m => m.Ligne == 0 && m.Quantite > 0 && !m.Affectation)
                .Concat(lot.SelectMany(b => b.Mouvements.Where(m => m.Affectation || !(m.Ligne == 0 && m.Quantite > 0))))
                .Select(m => (Date: m.Date ?? (m.Quantite > 0 ? DateOnly.MaxValue : DateOnly.MinValue), m.Quantite)).ToList();
            var cumul = stock + mouvements.Where(m => m.Date <= date).Sum(m => m.Quantite);
            var plusBas = cumul;
            foreach (var jour in mouvements.Where(m => m.Date > date).GroupBy(m => m.Date).OrderBy(g => g.Key))
            {
                cumul += jour.Sum(m => m.Quantite);
                plusBas = Math.Min(plusBas, cumul);
            }
            disponibles[lot.Key] = Math.Max(0, plusBas);
        }

        var resultat = new List<(BlocAppelEdi, int)>();
        var reste = quantite;
        foreach (var b in t.Blocs)
        {
            if (reste <= 0) break;
            var q = Math.Min(disponibles[(b.Of, b.CleOf)], reste);
            if (arrondir) q -= q % emballage;
            if (q <= 0) continue;
            resultat.Add((b, (int)q));
            disponibles[(b.Of, b.CleOf)] -= q;
            reste -= q;
        }
        return resultat;
    }

    private async Task ExecuterAsync(int societe, long id, LigneEdi l, int adresse, OperationEdi op, HashSet<string> acceptes, bool simuler,
        CancellationToken ct)
    {
        switch (op.Type)
        {
            case TypeOperation.Supprimer:
                await lignes.SupprimerAppelEdiAsync(op.Commande, op.NumeroLigne, donnees.Delier(societe, op.Commande), simuler, ct);
                return;
            case TypeOperation.Creer:
            {
                var a = await lignes.NouvelAsync(op.Commande, op.Bloc!.LigneDemande, ct);
                PreparerAppel(a, l, adresse, op);
                a.AvertissementsAcceptes = [.. acceptes];
                await lignes.EnregistrerAppelEdiAsync(op.Commande, a, donnees.Lier(societe, id, op.Commande, op.Bloc.LigneDemande), simuler, ct);
                return;
            }
            default:
            {
                var a = await lignes.LireAsync(op.Commande, op.NumeroLigne, ct) ?? throw new RegleMetierException("Cette ligne n'existe plus.");
                (a.Quantite, a.DateLivraison) = (op.Quantite, op.Date);
                a.AvertissementsAcceptes = [.. acceptes];
                await lignes.EnregistrerAppelEdiAsync(op.Commande, a, donnees.Lier(societe, id, op.Commande, op.Bloc!.LigneDemande), simuler, ct);
                return;
            }
        }
    }

    // Nouvel appel : n° d'appel « commande-poste » (15 caractères, DNAPPE), date d'appel = date de la commande EDI, adresse
    // = n° d'adresse de l'EDI quand il est connu (sinon celle de la ligne « à la demande »)
    internal static void PreparerAppel(LigneSaisie a, LigneEdi l, int adresse, OperationEdi op)
    {
        (a.Quantite, a.DateLivraison) = (op.Quantite, op.Date);
        a.NumeroAppel = TraitementAppelsEdiDb2.Tronquer(l.NumeroAppel, 15);
        a.DateAppel = l.DateCommande ?? a.DateAppel;
        if (adresse == 0) return;
        (a.NumeroAdresse, a.AdresseSiege) = (adresse, false);
        a.AdresseRaisonSociale = a.AdresseRue1 = a.AdresseRue2 = a.AdresseCodePostal = a.AdresseVille = a.AdressePays = "";
    }
}

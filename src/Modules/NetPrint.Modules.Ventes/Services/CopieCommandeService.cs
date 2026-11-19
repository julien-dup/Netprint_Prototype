using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Copie d'une commande (option 3 de DOS500S, DOS505 SPCOP) par les services de la saisie : en-tête (ISaisieCommandes :
// contrôles du client, valeurs par défaut, n° de dossier), paramètres de facturation automatique (IFacturationAutomatique),
// puis, en option, les lignes (SaisieLignesService : contrôles de CTL520, prix, stocks), avec les droits DOS500C.
// Zones reprises de la commande copiée, comme SPCOP : désignations, date ou semaine de livraison, monnaie, interlocuteur,
// référence et date de commande du client, code de vente, type de facturation, paramètres de facturation automatique.
// Le reste vient du client, comme une création (représentant, commission, règlement, port, adresse d'ARC...).
// ÉCARTS (à valider) : le texte complémentaire (AB0011) est repris aussi ; les lignes peuvent être copiées (demande de
// David du 19/11), sauf les appels de livraison ; les contrôles du client (encours compris) sont ceux d'une création
// (SPCOP passait directement à l'écran 2).
// =====================================================================
internal sealed class CopieCommandeService(ISaisieCommandes commandes, SaisieLignesService lignes, IFacturationAutomatique facturation,
    LignesCommandeDb2 donnees, IUtilisateurCourant utilisateur) : ICopieCommande
{
    public async Task<PreparationCopie> PreparerAsync(CleCommande source, bool forcerQualite = false, CancellationToken ct = default,
        bool forcerEncours = false)
    {
        var u = await utilisateur.ExigerAsync();
        var s = await LireSourceAsync(source, ct);
        var e = await commandes.PreparerAsync(new DebutCommande
        {
            CompteGeneral = s.CompteGeneral, CompteClient = s.CompteClient, TypeCommande = s.TypeCommande,
            Enseigne = s.Enseigne == "" ? null : s.Enseigne, ForcerQualite = forcerQualite, ForcerEncours = forcerEncours,
        }, ct);
        Reprendre(e, s);
        var numeros = await donnees.NumerosLignesAsync(u.Societe, source, ct);
        return new(source, e, numeros.Count(n => !n.Appel), numeros.Count(n => n.Appel));
    }

    // Zones de SPCOP (DOS505 l. 1615-1666), plus le texte complémentaire
    internal static void Reprendre(EnteteSaisie e, EnteteSaisie s)
    {
        e.Designation1 = s.Designation1;
        e.Designation2 = s.Designation2;
        e.DateLivraison = s.DateLivraison;
        e.SemaineLivraison = s.SemaineLivraison;
        e.AnneeLivraison = s.AnneeLivraison;
        if (s.Monnaie != "") e.Monnaie = s.Monnaie;
        e.Interlocuteur = s.Interlocuteur;
        e.ReferenceCommandeClient = s.ReferenceCommandeClient;
        e.DateCommandeClient = s.DateCommandeClient;
        if (s.CodeVente != "") e.CodeVente = s.CodeVente;
        e.TypeFacturation = s.TypeFacturation;
        e.TexteComplementaire = s.TexteComplementaire;
        (e.TexteSurArc, e.TexteSurBl, e.TexteSurFacture) = (s.TexteSurArc, s.TexteSurBl, s.TexteSurFacture);
    }

    public async Task<ResultatCopie> CopierAsync(DemandeCopie d, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await LireSourceAsync(d.Source, ct);
        if (d.AvecLignes && d.DateLivraisonLignes is null)
            throw new RegleMetierException("La date de livraison des lignes copiées est obligatoire.");
        // Lignes lues avant la création : une ligne disparue entre-temps n'arrête pas la copie
        var sources = new List<LigneSaisie>();
        if (d.AvecLignes)
            foreach (var (numero, appel) in await donnees.NumerosLignesAsync(u.Societe, d.Source, ct))
                if (!appel && await donnees.LigneAsync(u.Societe, d.Source, numero, ct) is { } l) sources.Add(l);

        var cle = await commandes.CreerAsync(d.Entete, ct);
        var remarques = new List<string>();
        try
        {
            // Article composé : ses composants sont les lignes copiées de la commande d'origine (prix et quantités qu'on leur a
            // donnés), rattachées au nouveau n° du composé ; ses composants ne sont pas recréés d'après la nomenclature
            var numeros = new Dictionary<int, int>();
            foreach (var source in sources)
            {
                var composee = source.EstComposant && numeros.TryGetValue(source.LigneComposee, out var n) ? n : 0;
                numeros[source.NumeroLigne] = await CopierLigneAsync(cle, source, composee, sources.Any(x => x.LigneComposee == source.NumeroLigne), d, ct);
            }
        }
        catch (Exception ex)
        {
            await AnnulerAsync(cle, ex);
            throw;
        }
        if (await CopierFacturationAsync(d.Source, cle, ct) is { } remarque) remarques.Add(remarque);
        return new(cle, sources.Count, remarques);
    }

    // composee : n° (dans la nouvelle commande) de l'article composé dont la ligne est un composant ; avecComposants : la ligne
    // est un article composé dont les composants sont copiés à part
    private async Task<int> CopierLigneAsync(CleCommande cle, LigneSaisie source, int composee, bool avecComposants, DemandeCopie d,
        CancellationToken ct)
    {
        var n = source.NumeroLigne;
        var l = CopieLigne(source, d.DateLivraisonLignes!.Value,
            d.AvertissementsAcceptes.Where(a => a.StartsWith($"{n}:")).Select(a => a[(a.IndexOf(':') + 1)..]));
        l.LigneComposee = composee;
        try { return await lignes.EnregistrerAsync(cle, l, !avecComposants, ct); }
        catch (SaisieInvalideException ex) when (ex.Forcable)
        {
            // Zone « n° de ligne:code » : l'avertissement n'est accepté que pour cette ligne
            throw new SaisieInvalideException([.. ex.Erreurs.Select(e => new ErreurSaisie($"{n}:{e.Zone}", $"Ligne {n} ({source.Article}) : {e.Message}"))])
                { Forcable = true };
        }
        catch (SaisieInvalideException ex)
        {
            throw new RegleMetierException($"Ligne {n} ({source.Article}) : {string.Join(" ", ex.Erreurs.Select(e => e.Message))}");
        }
        catch (RegleMetierException ex) { throw new RegleMetierException($"Ligne {n} ({source.Article}) : {ex.Message}"); }
    }

    // Ligne copiée : duplication (option 3 de NEG520), à la date de livraison demandée
    internal static LigneSaisie CopieLigne(LigneSaisie source, DateOnly livraison, IEnumerable<string> acceptes)
    {
        var l = SaisieLignesService.Dupliquer(source);
        l.DateLivraison = livraison;
        l.AvertissementsAcceptes = [.. acceptes];
        return l;
    }

    // Paramètres de facturation automatique de la commande copiée (SPCOP : AB001FA rechargé). Un refus (adresse supprimée
    // depuis, droit de modification absent...) laisse les valeurs du client écrites à la création : remarque renvoyée
    private async Task<string?> CopierFacturationAsync(CleCommande source, CleCommande cle, CancellationToken ct)
    {
        try
        {
            if (await facturation.LireAsync(source, ct) is not { } f || await facturation.LireAsync(cle, ct) is not { } cible) return null;
            f.Empreinte = cible.Empreinte;
            await facturation.EnregistrerAsync(cle, f, ct);
            return null;
        }
        catch (Exception ex) when (ex is RegleMetierException or SaisieInvalideException)
        {
            return $"Paramètres de facturation automatique non repris ({ex.Message}) : ceux du client ont été gardés.";
        }
    }

    // Commande commencée supprimée (annulation de sa création, sans le droit de suppression de l'utilisateur)
    private async Task AnnulerAsync(CleCommande cle, Exception origine)
    {
        try { await lignes.AnnulerCreationAsync(cle, CancellationToken.None); }
        catch (Exception ex)
        {
            throw new RegleMetierException($"{origine.Message}\nLa commande {cle.Libelle} a été créée sans toutes ses lignes et n'a pas pu être " +
                $"supprimée ({ex.Message}) : supprimez-la depuis la liste des commandes.");
        }
    }

    private async Task<EnteteSaisie> LireSourceAsync(CleCommande source, CancellationToken ct) =>
        await commandes.LireAsync(source, ct)
            ?? throw new RegleMetierException($"La commande {source.Libelle} n'existe pas ou ne vous est pas accessible.");
}

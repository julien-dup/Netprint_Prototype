using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Articles à fabriquer d'un OF (DOS591, lot P6b ; table AB0020, fiche docs/production/fiches/DOS591.md) : lien article ↔ OF ↔
// commande servie, quantité lancée, quantité affectée, quantité fabriquée (lecture seule), date de fin de fabrication, dépôt de
// destination ; solde et réactivation d'une ligne ; chargement des lignes d'une commande (F17).
//   - Dossiers de type 2 seulement (DOS510) ; dossier sous-traité (CCOP11 = O) en lecture seule (R14) ; droits de modification
//     de DOS500C (DOS591 n'en a pas en propre).
//   - Contrôles (SPCTL) : quantité lancée obligatoire, affectée ≤ lancée, commande obligatoire avec une quantité affectée ;
//     article obligatoire, connu, non clôturé, inchangé si une quantité est fabriquée ; commande connue, de type 3 (article de
//     négoce) ou 4 (produit fini) ; date de fin obligatoire ; doublon article + indice + commande ; concordance avec l'étude du
//     dossier (ETU010E / ETU010D : articles gérés en stock sans AOPT6 = O, dans les deux sens, R10).
//   - Lignes protégées : soldées, et lignes LATYPE = S (affectation du stock restant d'une fabrication à une nouvelle commande,
//     David 14/11).
//   - Enregistrement : une transaction, n° de ligne stables (DOS591 effaçait et réécrivait tout : ÉCART) ; ligne retirée (pas si
//     fabriquée ou soldée) : sa répartition ABREPD et sa fiche de composition AFC020 effacées, son BAG AB009 si l'article ne
//     reste sur aucune ligne ; attendu des articles touchés recalculé (Noyau.Stock.AttenduStock, STOCK04 natif).
//   - Chargement d'une commande (F17) : par article non exclu (SPF010.AOPT1 ≠ N), reste à livrer des lignes non soldées
//     (DOS591 prenait la quantité commandée de la 1re ligne puis le reste des suivantes, sans écarter les soldées : anomalie 3) ;
//     quantités lancée et affectée = ce reste ; date de fin = date de livraison du dossier.
//   - À reprendre : contrôles faits hors de la transaction d'écriture (articles, commandes, étude), une lecture par article.
//   - Non repris : dates et gestion du BAG (CloudFlow), événements de ligne, purge des réservations d'un dossier PET, mode
//     « ajout au lancement » de NEG515 (fait par le lancement), contrôle « article de frais déjà sur un autre OF » (DOS0075).
// =====================================================================
public interface IArticlesAFabriquer
{
    Task<ArticlesAFabriquerLus?> LireAsync(int numero, string cle, CancellationToken ct = default);

    // Lignes proposées depuis une commande de type 3 ou 4 (à ajouter à l'écran)
    Task<IReadOnlyList<LigneArticle>> LignesCommandeAsync(int numero, string cle, int commande, string cleCommande, CancellationToken ct = default);

    // SaisieArticlesInvalideException : erreurs par ligne ; RegleMetierException : droits, dossier, modification concurrente
    Task EnregistrerAsync(int numero, string cle, IReadOnlyList<LigneArticle> lignes, string empreinte, CancellationToken ct = default);
}

public sealed record ArticlesAFabriquerLus(int Numero, string Cle, string Designation, bool Solde, bool SousTraite, bool Modifiable,
    long QuantiteDossier, DateOnly? DateLivraison, IReadOnlyList<LigneArticle> Lignes, string Empreinte);

public sealed class LigneArticle
{
    public int Ligne { get; set; }                    // 0 : nouvelle ligne
    public string Article { get; set; } = "";
    public string Indice { get; set; } = "";
    public long? QuantiteLancee { get; set; }         // LAQTEC
    public long? QuantiteAffectee { get; set; }       // LAQTEA
    public int? Commande { get; set; }                // LADOSC / LACLDC
    public string CleCommande { get; set; } = "";
    public DateOnly? DateFin { get; set; }            // LADTFF
    public int? Depot { get; set; }                   // LADEPD
    public bool Soldee { get; set; }                  // LASOLD = O

    // Lus
    public decimal Fabriquee { get; set; }            // LAQTEF
    public string Type { get; set; } = "";            // LATYPE (S : affectation de stock restant, protégée)
    public string Designation { get; set; } = "";
    public string ReferenceImprimee { get; set; } = "";
    public PastilleBag Bag { get; set; }              // dernier cycle AB009 de l'article sur le dossier (SPBAG)

    public bool Protegee => Type == "S";

    public LigneArticle Copier() => (LigneArticle)MemberwiseClone();
}

// Pastille BAG d'une ligne (DOS591 SPBAG) : « B » rouge (en attente) ou vert (retourné)
public enum PastilleBag { Aucune, EnAttente, Retourne }

public sealed record ErreurArticle(int Index, string Zone, string Message);

public sealed class SaisieArticlesInvalideException(IReadOnlyList<ErreurArticle> erreurs) : Exception(string.Join(" ", erreurs.Select(e => e.Message)))
{
    public IReadOnlyList<ErreurArticle> Erreurs { get; } = erreurs;
}

// Références d'une ligne : article connu / clôturé / type (ATYPEA) / géré en stock sans AOPT6 ; commande connue et son type
internal sealed record ReferencesArticle(bool ArticleExiste, bool Cloture, string TypeArticle, bool CompteDansEtude, bool CommandeExiste, string TypeCommande);

internal sealed class ArticlesAFabriquerService(ArticlesAFabriquerDb2 donnees, SaisieEnteteDossierDb2 droits, ITiers tiers, IUtilisateurCourant utilisateur)
    : IArticlesAFabriquer
{
    public async Task<ArticlesAFabriquerLus?> LireAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lu = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), await tiers.RepresentantImposeAsync(ct), ct);
        if (lu is null) return null;
        var modifiable = !lu.Solde && !lu.SousTraite && await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct);
        return lu with { Modifiable = modifiable, Empreinte = Empreinte(lu.Lignes) };
    }

    public async Task<IReadOnlyList<LigneArticle>> LignesCommandeAsync(int numero, string cle, int commande, string cleCommande, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await donnees.LignesCommandeAsync(u.Societe, numero, UrlsProduction.CleLue(cle), commande, UrlsProduction.CleLue(cleCommande),
                   await tiers.RepresentantImposeAsync(ct), ct)
               ?? throw new RegleMetierException($"La commande {commande:00000}/{cleCommande} n'existe pas ou n'est pas une commande (type 3 ou 4).");
    }

    public async Task EnregistrerAsync(int numero, string cle, IReadOnlyList<LigneArticle> lignes, string empreinte, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.");
        var representant = await tiers.RepresentantImposeAsync(ct);
        var c = UrlsProduction.CleLue(cle);
        var lu = await donnees.LireAsync(u.Societe, numero, c, representant, ct)
                 ?? throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus ou ne vous est pas accessible.");
        if (lu.SousTraite) throw new RegleMetierException("Le dossier est sous-traité : ses articles à fabriquer ne se modifient pas ici.");
        var saisies = lignes.Select(Normaliser).ToList();
        var anciennes = lu.Lignes.ToDictionary(l => l.Ligne);
        var erreurs = Controler(saisies, anciennes, await donnees.VerifierAsync(u.Societe, saisies, ct), await donnees.EtudeAsync(u.Societe, numero, c, ct));
        if (erreurs.Count > 0) throw new SaisieArticlesInvalideException(erreurs);
        await donnees.EnregistrerAsync(u.Societe, u.Profil, numero, c, saisies, empreinte, Empreinte, representant, ct);
    }

    internal static string Empreinte(IEnumerable<LigneArticle> lignes) => string.Join("§", lignes.OrderBy(l => l.Ligne).Select(l => string.Join("|",
        l.Ligne, l.Article, l.Indice, l.QuantiteLancee, l.QuantiteAffectee, l.Commande, l.CleCommande, l.DateFin, l.Depot, l.Soldee, l.Fabriquee, l.Type)));

    // SPBAG : sur le dernier cycle AB009 (F9LIG le plus grand), code action vide ou M, ou pas de date de retour → en attente ;
    // sinon retourné ; pas de cycle → pas de pastille
    internal static PastilleBag Pastille(bool cycle, string action, int dateRetour) =>
        !cycle ? PastilleBag.Aucune
        : action.Trim() is "" or "M" || dateRetour == 0 ? PastilleBag.EnAttente
        : PastilleBag.Retourne;

    internal static LigneArticle Normaliser(LigneArticle saisie)
    {
        var l = saisie.Copier();
        static string Code(string? v, int n) => (v ?? "").Trim().ToUpperInvariant() is var t && t.Length > n ? t[..n] : (v ?? "").Trim().ToUpperInvariant();
        l.Article = Code(l.Article, 15);
        l.Indice = Code(l.Indice, 2);
        l.CleCommande = Code(l.CleCommande, 1);
        if (l.Commande == 0) l.Commande = null;
        if (l.QuantiteAffectee == 0) l.QuantiteAffectee = null;
        if (l.QuantiteLancee == 0) l.QuantiteLancee = null;
        if (l.Depot == 0) l.Depot = null;
        return l;
    }

    // Contrôles de SPCTL ; anciennes : lignes enregistrées (article inchangé si fabriqué) ; etude : articles de l'étude du dossier
    // (null sans étude)
    internal static List<ErreurArticle> Controler(IReadOnlyList<LigneArticle> lignes, IReadOnlyDictionary<int, LigneArticle> anciennes,
        IReadOnlyList<ReferencesArticle> refs, IReadOnlySet<string>? etude)
    {
        var e = new List<ErreurArticle>();
        for (var i = 0; i < lignes.Count; i++)
        {
            var l = lignes[i];
            var r = refs[i];
            void Erreur(string zone, string message) => e.Add(new(i, zone, message));
            if (l.Ligne > 0 && anciennes.TryGetValue(l.Ligne, out var a) && (a.Soldee && l.Soldee || a.Protegee)) continue;   // protégée, inchangée
            // Article d'une ligne fabriquée : figé, même si la ligne est soldée dans la même saisie
            if (l.Ligne > 0 && anciennes.TryGetValue(l.Ligne, out var fab) && fab.Fabriquee != 0 && (fab.Article != l.Article || fab.Indice != l.Indice))
            {
                Erreur(nameof(l.Article), "L'article ne peut plus changer : une quantité est déjà fabriquée.");
                continue;
            }
            if (l.Soldee) continue;
            if (l.QuantiteLancee is not > 0) Erreur(nameof(l.QuantiteLancee), "La quantité lancée est obligatoire.");
            else if (l.QuantiteLancee > 99_999_999) Erreur(nameof(l.QuantiteLancee), "Quantité de 1 à 99 999 999.");
            else if (l.QuantiteAffectee > l.QuantiteLancee) Erreur(nameof(l.QuantiteAffectee), "La quantité affectée ne peut pas dépasser la quantité lancée.");
            if (l.QuantiteAffectee is > 0 && l.Commande is null) Erreur(nameof(l.Commande), "La commande est obligatoire avec une quantité affectée.");
            if (l.Article == "") Erreur(nameof(l.Article), "L'article est obligatoire.");
            else if (l.Ligne > 0 && anciennes.TryGetValue(l.Ligne, out var avant) && avant.Fabriquee != 0 && (avant.Article != l.Article || avant.Indice != l.Indice))
                Erreur(nameof(l.Article), "L'article ne peut plus changer : une quantité est déjà fabriquée.");
            else if (!r.ArticleExiste) Erreur(nameof(l.Article), "Article inconnu.");
            else if (r.Cloture) Erreur(nameof(l.Article), "Article clôturé.");
            if (l.Commande is not null)
            {
                if (!r.CommandeExiste) Erreur(nameof(l.Commande), "Commande inconnue.");
                else if (r.TypeCommande is not ("3" or "4")) Erreur(nameof(l.Commande), "Ce n'est pas une commande (type 3 ou 4).");
                else if (r.ArticleExiste && (r.TypeCommande == "3" && r.TypeArticle != "1" || r.TypeCommande == "4" && r.TypeArticle != "2"))
                    Erreur(nameof(l.Article), r.TypeCommande == "3" ? "Une commande de négoce sert un article de négoce." : "Une commande de produit fini sert un produit fini.");
            }
            if (l.DateFin is null) Erreur(nameof(l.DateFin), "La date de fin de fabrication est obligatoire.");
            if (l.Depot is < 0 or > 999) Erreur(nameof(l.Depot), "Dépôt de 1 à 999.");
        }
        // Doublons article + indice + commande
        foreach (var g in lignes.Select((l, i) => (l, i)).Where(x => x.l.Article != "")
                     .GroupBy(x => (x.l.Article, x.l.Indice, x.l.Commande, x.l.CleCommande)).Where(g => g.Count() > 1))
            foreach (var (_, i) in g.Skip(1)) e.Add(new(i, nameof(LigneArticle.Article), "Cet article est déjà sur une autre ligne pour la même commande."));
        // Concordance avec l'étude
        if (etude is not null)
        {
            var dansListe = lignes.Select((l, i) => (l, i)).Where(x => !x.l.Soldee && refs[x.i].CompteDansEtude).ToList();
            foreach (var (l, i) in dansListe.Where(x => !etude.Contains(Cle(x.l.Article, x.l.Indice))))
                e.Add(new(i, nameof(l.Article), "Cet article n'est pas dans l'étude du dossier."));
            var presents = lignes.Select(l => Cle(l.Article, l.Indice)).ToHashSet();
            foreach (var manquant in etude.Where(a => !presents.Contains(a)))
                e.Add(new(-1, "", $"L'article {manquant.Replace("|", " ").Trim()} de l'étude du dossier manque dans la liste."));
        }
        return e;
    }

    internal static string Cle(string article, string indice) => $"{article}|{indice}";
}

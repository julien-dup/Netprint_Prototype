using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Socle;
using NetPrint.Socle.Session;
using A = NetPrint.Modules.Ventes.Contrats.AvertissementsLigne;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Articles avec nomenclature (SPFNOM) : NEG520 l. 4727-4830, CTL520 l. 996-1027.
// À la création (ou à la duplication) d'une ligne d'un article composé, chaque composant reçoit sa ligne, juste après lui
// et dans la même transaction : image de la ligne du composé (statut, adresse, dates, code vente...), article, désignation,
// textes et norme du composant, quantité = quantité du composé × ANQTE, prix à zéro, gratuit, ou « prix à définir » si le
// composant est à facturer (ANOPT1 = O), prix de cession (ou de revient) du composant, DNLCOM = n° de la ligne du composé.
// Un appel de livraison sur un composé « à la demande » crée l'appel de chaque composant sur sa propre ligne « à la demande »
// (DNLCOM = la ligne d'origine du composé), même quantité × ANQTE, sans contrôle de dépassement (comme NEG520).
// Contrôle (CTL520 ind. 63) : disponible insuffisant d'un composant géré en stock, avertissement à accepter.
// ÉCARTS (à valider, D25) : unité de l'article sur la ligne du composant (NEG520 la laissait vide) ; composant inexistant
// refusé (NEG520 écrivait la ligne sans désignation) ; suppression du composé = suppression de ses composants ; le disponible
// insuffisant s'accepte (CTL520 : à la 2e Entrée).
// La modification de la quantité du composé ne change pas ses composants, comme NEG520.
// =====================================================================
internal sealed partial class SaisieLignesService
{
    private async Task<List<(LigneSaisie Ligne, long Tnum)>> ComposantsAsync(UtilisateurConnecte u, ContexteLigne c, LigneSaisie compose,
        CancellationToken ct)
    {
        var liste = new List<(LigneSaisie, long)>();
        var erreurs = new List<ErreurSaisie>();
        var avertissements = new List<ErreurSaisie>();
        foreach (var (article, indice, quantite, aFacturer) in await donnees.NomenclatureAsync(u.Societe, compose.Article, compose.Indice, ct))
        {
            if (await donnees.ArticleAsync(u.Societe, article, indice, ct) is not { } a)
            {
                erreurs.Add(new(nameof(LigneSaisie.Article), MessagesLigne.ComposantInexistant(article, indice)));
                continue;
            }
            var k = Composant(c, compose, a, article, indice, quantite, aFacturer);
            if (a.StockControle && LignesCommandeDb2.TypeStock(a, c.TypesStock) is { } typeStock
                && !compose.AvertissementsAcceptes.Contains(A.StockComposant))
            {
                var (entree, reserve) = await donnees.StockAsync(u.Societe, typeStock, c.Depot, article, indice, ct);
                if (Disponible(entree, reserve, k.Quantite ?? 0) is { } dispo)
                    avertissements.Add(new(A.StockComposant, MessagesLigne.StockComposant(article, dispo, k.Quantite ?? 0)));
            }
            liste.Add((k, await donnees.TnumAsync(u.Societe, k.Unite, ct) ?? 0));
        }
        if (erreurs.Count > 0) throw new SaisieInvalideException(erreurs);
        if (avertissements.Count > 0) throw new SaisieInvalideException(avertissements) { Forcable = true };
        return liste;
    }

    // CTL520 : (entrée − réservé) − besoin < 0 → le disponible (null s'il suffit)
    internal static decimal? Disponible(decimal entree, decimal reserve, int besoin) =>
        entree - reserve - besoin < 0 ? entree - reserve : null;

    // Ligne d'un composant : image de la ligne du composé, article et prix du composant
    internal static LigneSaisie Composant(ContexteLigne c, LigneSaisie compose, ArticleLigne a, string article, string indice, int quantite,
        bool aFacturer)
    {
        var k = compose.Copier();
        k.NumeroLigne = 0;
        (k.Article, k.Indice, k.ArticleComplete) = (article, indice, $"{article}|{indice}");
        k.Designation = a.Designation;
        k.Texte = string.Join("\n", a.Textes).TrimEnd('\n');
        (k.Norme, k.Emplacement, k.Unite, k.Emballage, k.SaisieEnUc) = (a.Norme, a.Emplacement, a.Unite, a.Emballage, a.SaisieEnUc);
        k.Quantite = (compose.Quantite ?? 0) * quantite;
        k.QuantiteUc = null;
        k.MaxiLivrable = compose.MaxiLivrable is > 0 and var m ? m * quantite : null;
        k.MaxiSaisi = k.MaxiLivrable is not null;
        (k.PrixBrut, k.Remise, k.PrixNet, k.Montant, k.PrixSaisi, k.SourcePrix) = (0, null, 0, 0, true, "");
        (k.Gratuite, k.PrixADefinir) = (!aFacturer, aFacturer);
        var cession = c.PrixCessionObligatoire ? a.PrixCession : a.PrixRevient;
        k.PrixCession = cession > 0 ? cession : null;
        k.Devis = null;
        k.LigneComposee = 0;                   // posé à l'écriture, avec le n° de la ligne du composé
        k.ArticleEnregistre = k.IndiceEnregistre = k.Empreinte = "";
        k.AvertissementsAcceptes = [];
        return k;
    }

    // Appels des composants d'un appel sur un composé « à la demande » : une ligne par composant « à la demande » de l'origine,
    // non soldée ; quantité = quantité de l'appel × ANQTE (à défaut, rapport des quantités des deux contrats)
    private async Task<List<(LigneSaisie Ligne, long Tnum)>?> AppelsComposantsAsync(UtilisateurConnecte u, ContexteLigne c,
        CleCommande commande, LigneSaisie origine, LigneSaisie appel, CancellationToken ct)
    {
        var numeros = await donnees.LignesComposantsAsync(u.Societe, commande, origine.NumeroLigne, ct);
        if (numeros.Count == 0) return null;
        var nomenclature = await donnees.NomenclatureAsync(u.Societe, origine.Article, origine.Indice, ct);
        var liste = new List<(LigneSaisie, long)>();
        foreach (var n in numeros)
        {
            if (await donnees.LigneAsync(u.Societe, commande, n, ct) is not { Statut: StatutsLigne.ALaDemande, Soldee: false } k) continue;
            var parComposant = nomenclature.Where(x => x.Article == k.Article && x.Indice == k.Indice).Select(x => (int?)x.Quantite).FirstOrDefault();
            var a = await donnees.ArticleAsync(u.Societe, k.Article, k.Indice, ct);
            var l = AppelComposant(k, appel, origine, parComposant);
            if (a is not null) l = await CompleterAsync(u.Societe, commande, c, l, a, ct);
            liste.Add((l, await donnees.TnumAsync(u.Societe, l.Unite, ct) ?? 0));
        }
        return liste;
    }

    internal static LigneSaisie AppelComposant(LigneSaisie origineComposant, LigneSaisie appel, LigneSaisie origine, int? parComposant)
    {
        var l = NouvelAppel(origineComposant);
        var quantite = appel.Quantite ?? 0;
        l.Quantite = parComposant is { } q ? quantite * q
            : origine.QuantiteOrigine > 0 ? (int)Math.Round((decimal)quantite * origineComposant.QuantiteOrigine / origine.QuantiteOrigine, MidpointRounding.AwayFromZero)
            : quantite;
        (l.DateLivraison, l.DateConfirmee, l.NumeroAppel, l.DateAppel) = (appel.DateLivraison, appel.DateConfirmee, appel.NumeroAppel, appel.DateAppel);
        (l.AdresseSiege, l.NumeroAdresse, l.AdresseRaisonSociale, l.AdresseRue1, l.AdresseRue2, l.AdresseCodePostal, l.AdresseVille, l.AdressePays) =
            (appel.AdresseSiege, appel.NumeroAdresse, appel.AdresseRaisonSociale, appel.AdresseRue1, appel.AdresseRue2, appel.AdresseCodePostal,
             appel.AdresseVille, appel.AdressePays);
        (l.Commentaire1, l.Commentaire2, l.Commentaire3) = (appel.Commentaire1, appel.Commentaire2, appel.Commentaire3);
        return l;
    }

    private async Task RecalculerStocksComposantsAsync(UtilisateurConnecte u, ContexteLigne c, List<(LigneSaisie Ligne, long Tnum)>? composants,
        CancellationToken ct)
    {
        foreach (var (k, _) in composants ?? [])
            await RecalculerStocksAsync(u, c, await donnees.ArticleAsync(u.Societe, k.Article, k.Indice, ct), k.Article, k.Indice, null, ct);
    }
}

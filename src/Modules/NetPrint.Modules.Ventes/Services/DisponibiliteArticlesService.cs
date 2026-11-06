using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Disponibilité article (navigateur logistique, commande ouverte) : contrôles des critères (Controle, BTN_Chargement),
// client déduit et périmètre représentant, puis mise en forme article par article (CommandeOuverteModifParcours,
// Traitement_appels, Proc_ReqNA, TotauxArticle). Le SQL est dans Donnees/DisponibiliteArticlesDb2.
// Écarts volontaires avec la fenêtre WinDev :
//  - une commande servie par plusieurs OF de l'article n'est rattachée qu'au premier (la fenêtre la répétait sous chacun
//    et comptait son reste à livrer plusieurs fois) ;
//  - le stock des lots qui ne sont pas des OF de l'article (achats de négoce, reprises) est compté (« stock hors OF »),
//    la fenêtre l'ignorait ;
//  - lignes non affectées : le stock restant après chaque appel part du disponible des OF (la fenêtre partait de 0) ;
//  - appels classés par date de livraison effective (DNDLIV, à défaut DNDATB) ; la fenêtre classait par date saisie ;
//  - même règle « ligne ouverte » (non soldée, reste à livrer) sous un OF et sans OF, quel que soit le statut ;
//  - surplus, qualité, avance : tous les lots de l'article (la fenêtre ne voyait que les lots des OF affichés).
// =====================================================================
internal sealed class DisponibiliteArticlesService(ISourceDisponibilite donnees, ISourceCommandes commandes, IUtilisateurCourant utilisateur)
    : IDisponibiliteArticles
{
    public async Task<ResultatDisponibilite> RechercherAsync(CriteresDisponibilite criteres, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var c = Normaliser(criteres);
        // Compte général : celui de la session par défaut (CPTEGEN du Parametre.Ini du navigateur)
        if (c.CompteGeneral is null or 0) c.CompteGeneral = u.CompteGeneral;
        Controler(c);

        // Client déduit de l'article, de la référence imprimée, de l'OF ou de la commande (R2)
        if (c.CompteClient is null or 0)
        {
            var clients = await donnees.DeduireClientsAsync(u.Societe, c, ct);
            // Plusieurs comptes possibles : ceux du compte général saisi (ou de la session) d'abord
            if (clients.Count > 1 && clients.Where(x => x.General == c.CompteGeneral).ToList() is { Count: > 0 } duGeneral) clients = duGeneral;
            if (clients.Count == 0) throw new RegleMetierException("Le compte auxiliaire doit être renseigné.");
            if (clients.Count > 1) throw new RegleMetierException("Plusieurs clients correspondent à ces critères : renseignez le client.");
            (c.CompteGeneral, c.CompteClient) = clients[0];
        }

        var gen = c.CompteGeneral ?? 0;
        var cli = c.CompteClient ?? 0;
        if (await donnees.LireClientAsync(u.Societe, gen, cli, ct) is not { } client)
            throw new RegleMetierException("Client inexistant.");
        // Périmètre représentant (R3)
        if (await commandes.RepresentantImposeAsync(u.Societe, u.Profil, ct) is { } impose && client.Representant != impose)
            throw new RegleMetierException($"Vous n'avez pas accès aux données du client {gen} {cli}.");

        var brut = await donnees.LireAsync(u.Societe, c, ct);
        var (articles, tronque) = Composer(brut);
        var droits = ConsultationCommandesService.Droits(
            await commandes.OptionsProgrammeAsync(ConsultationCommandesService.ProgrammeDroits, u.Profil, ct));
        return new(gen, cli, client.Nom, articles, tronque, droits.Modifier);
    }

    private static CriteresDisponibilite Normaliser(CriteresDisponibilite criteres)
    {
        var c = criteres.Copier();
        c.Article = c.Article.Trim().ToUpperInvariant();
        c.ReferenceImprimee = c.ReferenceImprimee.Trim();
        c.Onglet = c.Onglet.Trim().ToUpperInvariant();
        c.NumeroAppel = c.NumeroAppel.Trim();
        c.ReferenceCommande = c.ReferenceCommande.Trim();
        return c;
    }

    // Procédure Controle du navigateur (textes repris, « référence imprimée » accordée)
    internal static void Controler(CriteresDisponibilite c)
    {
        bool Rempli(string s) => s != "";
        var article = Rempli(c.Article);
        var reference = Rempli(c.ReferenceImprimee);
        var onglet = Rempli(c.Onglet);
        var produit = c.Produit is > 0;
        var of = c.Of is > 0;
        var commande = c.Commande is > 0;

        if (article && (reference || onglet || produit || of || commande))
            throw new RegleMetierException("Vous ne pouvez pas renseigner l'article avec la référence imprimée, le code onglet, le n° de produit, le n° d'OF ou le n° de commande.");
        if (reference && (onglet || produit || of || commande))
            throw new RegleMetierException("Vous ne pouvez pas renseigner la référence imprimée avec le code onglet, le n° de produit, le n° d'OF ou le n° de commande.");
        if (produit && (onglet || of || commande))
            throw new RegleMetierException("Vous ne pouvez pas renseigner le n° de produit avec le code onglet, le n° d'OF ou le n° de commande.");
        if (of && commande)
            throw new RegleMetierException("Vous ne pouvez pas renseigner le n° d'OF avec le n° de commande.");
        if (c.Archive && !(article || reference || of || commande))
            throw new RegleMetierException("L'article, la référence imprimée, le n° de commande ou l'OF doit être renseigné.");
        if ((Rempli(c.NumeroAppel) || Rempli(c.ReferenceCommande)) && c.CompteClient is null or 0)
            throw new RegleMetierException("Le client doit être renseigné.");
        if (c.CompteClient is null or 0 && !(article || reference || of || commande))
            throw new RegleMetierException("Le compte auxiliaire doit être renseigné.");
    }

    // ------------------------------------------------------------------
    // Mise en forme : un bloc par article, garde-fou de 10 000 lignes affichées
    // ------------------------------------------------------------------
    internal static (IReadOnlyList<DisponibiliteArticle> Articles, bool Tronque) Composer(DonneesDisponibilite brut)
    {
        var ofsParArticle = brut.Ofs.ToLookup(o => (o.Article, o.Indice));
        var lotsParArticle = brut.Lots.ToLookup(l => (l.Article, l.Indice));
        var lignesParArticle = brut.Lignes.ToLookup(l => (l.Article, l.Indice));

        var resultat = new List<DisponibiliteArticle>();
        var nbLignes = 0;
        var tronque = false;
        foreach (var a in brut.Articles)
        {
            var article = ComposerArticle(a, ofsParArticle[(a.Article, a.Indice)].ToList(), lotsParArticle[(a.Article, a.Indice)].ToList(),
                lignesParArticle[(a.Article, a.Indice)].ToList());
            if (article is null) continue;
            // Lignes affichées : en-tête et totaux de l'article, OF et leurs lignes, en-tête « sans OF » et ses lignes
            nbLignes += 2 + article.Ofs.Count + article.Ofs.Sum(o => o.Lignes.Count)
                + (article.NonAffectees.Count > 0 ? 1 + article.NonAffectees.Count : 0);
            if (nbLignes > LimitesRecherche.Maximum) { tronque = true; break; }
            resultat.Add(article);
        }
        return (resultat, tronque);
    }

    internal static DisponibiliteArticle? ComposerArticle(ArticleDispoBrut a, List<OfDispoBrut> lignesOf, List<LotDispoBrut> lots,
        List<LigneDispoBrute> lignes)
    {
        var stockMagasin = lots.Where(l => l.TypeDepot == "M").GroupBy(l => l.Lot).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantite));

        // OF : une ligne AB0020 par commande servie ; quantités des lignes actives (OF non soldé, dossier non « D »)
        var commandesPrises = new HashSet<(int, string)>();
        var ofs = new List<(OfDisponibilite Of, List<(int, string)> Commandes)>();
        foreach (var g in lignesOf.GroupBy(o => (o.Numero, o.Cle)))
        {
            var actives = g.Where(o => !o.Solde && o.EtatOf != "D").ToList();
            var lancee = actives.Sum(o => o.QuantiteLancee);
            var fabriquee = actives.Sum(o => o.QuantiteFabriquee);
            var lot = $"{g.Key.Numero:00000}{g.Key.Cle}";
            var commandes = g.Where(o => o.Commande > 0).Select(o => (o.Commande, o.CleCommande)).Distinct()
                .Where(commandesPrises.Add).ToList();
            ofs.Add((new OfDisponibilite(g.Key.Numero, g.Key.Cle, BaseDb2.DateAAAAMMJJ(g.Max(o => o.MiseADisposition)),
                g.All(o => o.Solde), g.Any(o => o.LotBloque), lancee, fabriquee, Math.Max(0, lancee - fabriquee),
                stockMagasin.GetValueOrDefault(lot), 0, []), commandes));
        }

        var lotsDesOf = ofs.Select(o => $"{o.Of.Numero:00000}{o.Of.Cle}").ToHashSet();
        var stockHorsOf = stockMagasin.Where(s => !lotsDesOf.Contains(s.Key)).Sum(s => s.Value);

        // Lignes sous chaque OF : appels ouverts puis lignes « à la demande » des commandes qu'il sert (Traitement_appels)
        var resultatOfs = new List<OfDisponibilite>();
        long resteOf = 0, disponibleOf = 0;
        foreach (var (of, commandes) in ofs)
        {
            var servies = commandes.ToHashSet();
            var siennes = lignes.Where(l => servies.Contains((l.Commande, l.Cle)) && (l.Statut == "3" || Ouverte(l))).ToList();
            var stockPhysique = of.LotBloque ? 0 : of.Stock;
            var appels = Projeter(siennes.Where(l => l.Statut != "3"), stockPhysique);
            var reste = siennes.Where(l => l.Statut != "3").Sum(Reste);
            var disponible = stockPhysique + (of.LotBloque ? 0 : of.EnCours) - reste;
            resteOf += reste;
            disponibleOf += disponible;
            resultatOfs.Add(of with { Disponible = disponible, Lignes = [.. appels, .. siennes.Where(l => l.Statut == "3").Select(l => Ligne(l, null))] });
        }

        // Lignes non affectées (Proc_ReqNA) : ouvertes, d'une commande servie par aucun OF de l'article
        var nonAffectees = lignes.Where(l => !commandesPrises.Contains((l.Commande, l.Cle)) && Ouverte(l)).ToList();
        if (resultatOfs.Count == 0 && nonAffectees.Count == 0) return null;
        var resteNa = nonAffectees.Where(l => l.Statut != "3").Sum(Reste);
        // Elles prennent ce qui reste des OF (stock et en-cours) : la dernière tombe sur le disponible de l'article
        var lignesNa = Projeter(nonAffectees.Where(l => l.Statut != "3"), disponibleOf + stockHorsOf)
            .Concat(nonAffectees.Where(l => l.Statut == "3").Select(l => Ligne(l, null))).ToList();

        long Depot(string type) => lots.Where(l => l.TypeDepot == type && l.Quantite > 0).Sum(l => l.Quantite);
        var totaux = new TotauxDisponibilite(
            EnCours: resultatOfs.Sum(o => o.EnCours),
            ResteALivrer: resteOf + resteNa,
            Stock: resultatOfs.Sum(o => o.Stock) + stockHorsOf,
            Disponible: disponibleOf + stockHorsOf - resteNa,
            Surplus: Depot("S"), Qualite: Depot("Q"), Avance: Depot("A"));

        return new(a.Article, a.Indice, a.Designation, a.ReferenceImprimee, a.Produit, a.Classement, a.LibelleClassement,
            a.Approvisionneur, a.StockAlerte, a.SeuilReappro, totaux, resultatOfs, lignesNa, stockHorsOf);
    }

    private static long Reste(LigneDispoBrute l) => Math.Max(0, l.Quantite - l.Livree);
    private static bool Ouverte(LigneDispoBrute l) => !l.Soldee && l.Quantite > l.Livree;

    // Date de livraison effective : la date confirmée (DNDLIV), à défaut la date saisie
    private static int DateEffective(LigneDispoBrute l) => l.DateConfirmee != 0 ? l.DateConfirmee : l.DateSaisie;

    // Appels dans l'ordre des dates de livraison effectives : stock restant après chacun (colonne Stock des lignes d'appel)
    private static List<LigneDisponibilite> Projeter(IEnumerable<LigneDispoBrute> appels, long depart)
    {
        var stock = depart;
        var resultat = new List<LigneDisponibilite>();
        foreach (var l in appels.OrderBy(DateEffective).ThenBy(l => l.Commande).ThenBy(l => l.NumeroLigne))
        {
            stock -= Reste(l);
            resultat.Add(Ligne(l, stock));
        }
        return resultat;
    }

    private static LigneDisponibilite Ligne(LigneDispoBrute l, long? stockApres) => new(
        new CleCommande(l.Commande, l.Cle), l.ReferenceCommandeClient, l.NumeroLigne, l.Statut == "3",
        l.Statut == "1" && l.LigneOrigine != 0, l.Soldee, l.CommandeModifiable, l.NumeroAppel,
        BaseDb2.DateAAAAMMJJ(l.DateAppel), BaseDb2.DateAAAAMMJJ(l.DateSaisie != 0 ? l.DateSaisie : l.DateConfirmee),
        l.DateSaisie != 0 && l.DateConfirmee != 0 && l.DateConfirmee != l.DateSaisie ? BaseDb2.DateAAAAMMJJ(l.DateConfirmee) : null,
        l.Quantite, l.Livree, l.Statut == "3" ? 0 : Reste(l), l.MaxiLivrable, l.Opr, l.Prix, l.Unite, l.Gratuite, l.PrixADefinir,
        stockApres);
}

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

    // ------------------------------------------------------------------
    // Analyses (AppelNonCouvert, StockAlerte, AnalyseReappro du navigateur)
    // ------------------------------------------------------------------
    public IReadOnlyList<DisponibiliteArticle> Analyser(IReadOnlyList<DisponibiliteArticle> articles, AnalyseDisponibilite analyse,
        DateOnly? dateArrete, bool avecSurplus)
    {
        if (analyse == AnalyseDisponibilite.AppelsNonCouverts && dateArrete is null)
            throw new RegleMetierException("La date d'arrêté doit être renseignée.");
        return [.. articles.Where(a => Retenu(a, analyse, dateArrete, avecSurplus))];
    }

    internal static bool Retenu(DisponibiliteArticle a, AnalyseDisponibilite analyse, DateOnly? dateArrete, bool avecSurplus)
    {
        var t = a.Totaux;
        var surplus = avecSurplus ? t.Surplus : 0;
        return analyse switch
        {
            // Un appel à livrer au plus tard à la date d'arrêté (ou sans date : servi le premier) que le stock, avec le surplus
            // s'il est compté, ne couvre pas
            AnalyseDisponibilite.AppelsNonCouverts => a.Ofs.SelectMany(o => o.Lignes).Concat(a.NonAffectees)
                .Any(l => l.StockApres + surplus < 0 && ((l.DateConfirmee ?? l.DateLivraison) is not { } d || d <= dateArrete)),
            // En besoin, ou disponible sous le stock d'alerte de l'article (StockAlerte du navigateur)
            AnalyseDisponibilite.StockAlerte => t.Disponible + surplus < Math.Max(0, a.StockAlerte),
            // Stock et en-cours livrables (hors lots bloqués : disponible + reste à livrer) sous le seuil de réapprovisionnement ;
            // articles sans seuil écartés
            AnalyseDisponibilite.Reappro => a.SeuilReappro != 0 && t.Disponible + t.ResteALivrer + surplus < a.SeuilReappro,
            _ => true,
        };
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
        // Une seule marque par dossier et type (deux marques au même horodatage : la première lue), un BAG par OF × article
        var bags = new Dictionary<(int, string, string, string), EtatBag>();
        foreach (var b in brut.Bags) bags[(b.Numero, b.Cle, b.Article, b.Indice)] = b.Etat;
        var complements = new Complements(
            brut.Marques.DistinctBy(m => (m.Numero, m.Cle, m.Marque)).ToLookup(m => (m.Numero, m.Cle)),
            bags,
            brut.Commentaires.ToLookup(c => (c.Article, c.Indice)),
            brut.Mouvements.ToLookup(m => (m.Article, m.Indice, m.Lot)));

        var resultat = new List<DisponibiliteArticle>();
        var nbLignes = 0;
        var tronque = brut.MouvementsTronques;
        foreach (var a in brut.Articles)
        {
            var article = ComposerArticle(a, ofsParArticle[(a.Article, a.Indice)].ToList(), lotsParArticle[(a.Article, a.Indice)].ToList(),
                lignesParArticle[(a.Article, a.Indice)].ToList(), complements);
            if (article is null) continue;
            // Lignes affichées : en-tête et totaux de l'article, OF et leurs lignes, en-tête « sans OF » et ses lignes
            nbLignes += 2 + article.Ofs.Count + article.Ofs.Sum(o => o.Lignes.Count + o.Mouvements.Count)
                + (article.NonAffectees.Count > 0 ? 1 + article.NonAffectees.Count : 0);
            if (nbLignes > LimitesRecherche.Maximum) { tronque = true; break; }
            resultat.Add(article);
        }
        return (resultat, tronque);
    }

    // Marques, BAG, commentaires et mouvements, indexés pour la composition
    internal sealed record Complements(
        ILookup<(int, string), MarqueBrute> Marques,
        IReadOnlyDictionary<(int, string, string, string), EtatBag> Bags,
        ILookup<(string, string), CommentaireBrut> Commentaires,
        ILookup<(string, string, string), MouvementBrut> Mouvements)
    {
        public static readonly Complements Aucun = new(
            Array.Empty<MarqueBrute>().ToLookup(m => (m.Numero, m.Cle)), new Dictionary<(int, string, string, string), EtatBag>(),
            Array.Empty<CommentaireBrut>().ToLookup(c => (c.Article, c.Indice)),
            Array.Empty<MouvementBrut>().ToLookup(m => (m.Article, m.Indice, m.Lot)));
    }

    internal static DisponibiliteArticle? ComposerArticle(ArticleDispoBrut a, List<OfDispoBrut> lignesOf, List<LotDispoBrut> lots,
        List<LigneDispoBrute> lignes, Complements? complements = null)
    {
        var x = complements ?? Complements.Aucun;
        // Commentaire le plus récent de la ligne ou de sa commande (EVCDCL = 0)
        var commentaires = x.Commentaires[(a.Article, a.Indice)].ToLookup(c => (c.Commande, c.Cle));
        string Commentaire(LigneDispoBrute l) => commentaires[(l.Commande, l.Cle)]
            .Where(c => c.Ligne == l.NumeroLigne || c.Ligne == 0).MaxBy(c => c.Numero)?.Texte ?? "";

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
                stockMagasin.GetValueOrDefault(lot), 0, [],
                x.Marques[(g.Key.Numero, g.Key.Cle)].Select(Marque).OfType<MarqueOf>().OrderBy(m => OrdreAtelier(m.Atelier)).ToList(),
                x.Bags.GetValueOrDefault((g.Key.Numero, g.Key.Cle, a.Article, a.Indice)),
                x.Mouvements[(a.Article, a.Indice, lot)].Select(Mouvement).ToList()), commandes));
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
            var appels = Projeter(siennes.Where(l => l.Statut != "3"), stockPhysique, Commentaire);
            var reste = siennes.Where(l => l.Statut != "3").Sum(Reste);
            var disponible = stockPhysique + (of.LotBloque ? 0 : of.EnCours) - reste;
            resteOf += reste;
            disponibleOf += disponible;
            resultatOfs.Add(of with
            {
                Disponible = disponible,
                Lignes = [.. appels, .. siennes.Where(l => l.Statut == "3").Select(l => Ligne(l, null, Commentaire(l)))],
            });
        }

        // Lignes non affectées (Proc_ReqNA) : ouvertes, d'une commande servie par aucun OF de l'article
        var nonAffectees = lignes.Where(l => !commandesPrises.Contains((l.Commande, l.Cle)) && Ouverte(l)).ToList();
        if (resultatOfs.Count == 0 && nonAffectees.Count == 0) return null;
        var resteNa = nonAffectees.Where(l => l.Statut != "3").Sum(Reste);
        // Elles prennent ce qui reste des OF (stock et en-cours) : la dernière tombe sur le disponible de l'article
        var lignesNa = Projeter(nonAffectees.Where(l => l.Statut != "3"), disponibleOf + stockHorsOf, Commentaire)
            .Concat(nonAffectees.Where(l => l.Statut == "3").Select(l => Ligne(l, null, Commentaire(l)))).ToList();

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
    private static List<LigneDisponibilite> Projeter(IEnumerable<LigneDispoBrute> appels, long depart, Func<LigneDispoBrute, string> commentaire)
    {
        var stock = depart;
        var resultat = new List<LigneDisponibilite>();
        foreach (var l in appels.OrderBy(DateEffective).ThenBy(l => l.Commande).ThenBy(l => l.NumeroLigne))
        {
            stock -= Reste(l);
            resultat.Add(Ligne(l, stock, commentaire(l)));
        }
        return resultat;
    }

    private static LigneDisponibilite Ligne(LigneDispoBrute l, long? stockApres, string commentaire) => new(
        new CleCommande(l.Commande, l.Cle), l.ReferenceCommandeClient, l.NumeroLigne, l.Statut == "3",
        l.Statut == "1" && l.LigneOrigine != 0, l.Soldee, l.CommandeModifiable, l.NumeroAppel,
        BaseDb2.DateAAAAMMJJ(l.DateAppel), BaseDb2.DateAAAAMMJJ(l.DateSaisie != 0 ? l.DateSaisie : l.DateConfirmee),
        l.DateSaisie != 0 && l.DateConfirmee != 0 && l.DateConfirmee != l.DateSaisie ? BaseDb2.DateAAAAMMJJ(l.DateConfirmee) : null,
        l.Quantite, l.Livree, l.Statut == "3" ? 0 : Reste(l), l.MaxiLivrable, l.Opr, l.Prix, l.Unite, l.Gratuite, l.PrixADefinir,
        stockApres, commentaire);

    private static MouvementLot Mouvement(MouvementBrut m) => new(
        BaseDb2.DateAAAAMMJJ(m.Date), m.Code, m.Libelle, m.Sens == "S" ? -m.Quantite : m.Quantite, m.Bl, m.NumeroAppel, m.Facture,
        // Commande seulement pour un mouvement de BL (une entrée de fabrication porte le n° de l'OF)
        m.Bl != 0 && m.Commande != 0 ? new CleCommande(m.Commande, m.CleCommande) : null);

    private static int OrdreAtelier(string atelier) => atelier switch { "Papier" => 0, "Impression" => 1, _ => 2 };

    // Proc_Marqueurs : SUP (réception du papier), IMP (impression), FAC (façonnage) ; statut, dates prévue (1) et réelle (2)
    internal static MarqueOf? Marque(MarqueBrute m)
    {
        string Jm(int d) => d == 0 ? "" : $"{d % 100:00}/{d / 100 % 100:00}";
        string Jma(int d) => d == 0 ? "" : $"{d % 100:00}/{d / 100 % 100:00}/{d / 10000 % 100:00}";
        string Suite(string bulle) => m.Commentaire == "" ? bulle : $"{bulle}\n{m.Commentaire}";
        var prevue = m.Date1 != 0 ? $"Prévue le {Jma(m.Date1)}\n" : "";
        var termine = m.Date1 != 0 ? $" le {Jma(m.Date1)}" : "";

        // Statuts communs du papier et du façonnage : 3 prévu, 4 livré, 5 livraison partielle
        MarqueOf? Livraison(string atelier) => m.Statut switch
        {
            "3" when m.Date1 != 0 => new(atelier, Jm(m.Date1), Suite(prevue.TrimEnd('\n')), "rouge"),
            "4" when m.Date2 != 0 => new(atelier, Jm(m.Date2), Suite($"{prevue}Livrée le {Jma(m.Date2)}"), "vert"),
            "5" when m.Date2 != 0 => new(atelier, Jm(m.Date2), Suite($"{prevue}Livraison partielle le {Jma(m.Date2)}"), "violet"),
            _ => null,
        };

        return (m.Marque, m.Statut) switch
        {
            ("SUP", "1") => new("Papier", "OK", "Disponible en stock", "vert"),
            ("SUP", "2") => new("Papier", "Cde", "À commander", "rouge"),
            ("SUP", "3") when m.Date1 == 0 => new("Papier", "Att. liv.", "En attente de livraison", "rouge"),
            ("SUP", "5") when m.Date2 == 0 => new("Papier", "Partiel", "Livraison partielle", "violet"),
            ("SUP", _) => Livraison("Papier"),
            ("IMP", "1") => new("Impression", "EC", "En cours", "violet"),
            ("IMP", "2") => new("Impression", "OK", $"Terminée{termine}", "vert"),
            ("FAC", "1") => new("Façonnage", "EC", "En cours", "violet"),
            ("FAC", "2") => new("Façonnage", "OK", $"Terminé{termine}", "vert"),
            ("FAC", _) => Livraison("Façonnage"),
            _ => null,
        };
    }
}

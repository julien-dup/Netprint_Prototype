using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Socle;
using NetPrint.Socle.Session;
using M = NetPrint.Modules.Ventes.Services.Import.MoteurImportCommande;

namespace NetPrint.Modules.Ventes.Services.Import;

// =====================================================================
// Import de lignes de commande depuis un fichier Excel (voir IImportCommande et MoteurImportCommande).
// Mêmes droits et mêmes refus que la saisie des lignes (commande soldée, sous-traitée reçue, droit de modification).
// =====================================================================
internal sealed class ImportCommandeService(SaisieLignesService saisie, LignesCommandeDb2 donnees, ModelesImportDb2 modeles,
    IUtilisateurCourant utilisateur) : IImportCommande
{
    private static DateOnly Aujourdhui => DateOnly.FromDateTime(DateTime.Today);

    public async Task<ModelesImport> ModelesAsync(CleCommande commande, CancellationToken ct = default)
    {
        var (u, c) = await saisie.ContexteAsync(commande, false, ct);
        var liste = await modeles.ListeAsync(u.Societe, c.CompteGeneral, c.CompteClient, ct);
        return liste is null ? new ModelesImport([], TableAbsente: true) : new ModelesImport(liste);
    }

    public async Task<ModeleImport> EnregistrerModeleAsync(ModeleImport modele, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var m = modele with { Nom = (modele.Nom ?? "").Trim() };
        if (m.Nom.Length > 60) throw new RegleMetierException("Le nom du modèle ne doit pas dépasser 60 caractères.");
        if ((m.CompteGeneral > 0) != (m.CompteClient > 0)) throw new RegleMetierException(MessagesLigne.ClientArticleIncomplet);
        var erreurs = ModelesImportRegles.Controler(m);
        if (erreurs.Count > 0) throw new SaisieInvalideException(erreurs.Select(e => new ErreurSaisie("", e)).ToList());
        if (await modeles.NomPrisAsync(u.Societe, m, ct)) throw new RegleMetierException($"Un modèle « {m.Nom} » existe déjà.");
        var id = await modeles.EnregistrerAsync(u.Societe, u.Profil, m, ct);
        return m with { Id = id };
    }

    public async Task SupprimerModeleAsync(int id, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await modeles.SupprimerAsync(u.Societe, id, ct)) throw new RegleMetierException("Ce modèle n'existe plus.");
    }

    public IReadOnlyList<ModeleImport> LireIni(byte[] contenu)
    {
        var liste = ModelesImportRegles.LireIni(ModelesImportRegles.DecoderIni(contenu));
        if (liste.Count == 0) throw new RegleMetierException("Ce fichier ne contient aucun modèle d'import (sections [TraitementN] avec un Nom).");
        return liste;
    }

    public async Task<ApercuImport> AnalyserAsync(CleCommande commande, FichierImport fichier, OptionsImport options, CancellationToken ct = default) =>
        (await AnalyserAsync(commande, fichier, options, false, ct)).Apercu;

    public async Task<ResultatImport> ImporterAsync(CleCommande commande, FichierImport fichier, OptionsImport options, CancellationToken ct = default)
    {
        var (apercu, resultat, u, c) = await AnalyserAsync(commande, fichier, options, true, ct);
        if (apercu.Bloque)
            throw new RegleMetierException("Le fichier contient des anomalies bloquantes : corrigez-les puis relancez l'analyse.");
        // Chaque avertissement doit avoir été vu et accepté (un avertissement apparu depuis l'aperçu relance l'analyse)
        if (apercu.Anomalies.Any(a => !a.Bloquante && !options.AvertissementsAcceptes.Contains(a)))
            throw new RegleMetierException("De nouveaux avertissements sont apparus depuis l'aperçu : relancez l'analyse, lisez-les et acceptez-les.");
        var (premiere, derniere) = await donnees.ImporterAsync(u.Societe, u.Profil, commande, c, resultat.Lignes, ct);

        // Réservé des articles importés recalculé (calcul natif de STOCK03) après la validation ; un échec, journalisé par
        // RecalculerStocksAsync, ne remet pas l'import en cause (les lignes sont écrites)
        foreach (var g in resultat.Lignes.DistinctBy(g => (g.Ligne.Article, g.Ligne.Indice)))
            await saisie.RecalculerStocksAsync(u, c, g.Fiche, g.Ligne.Article, g.Ligne.Indice, null, CancellationToken.None);
        return new ResultatImport(resultat.Lignes.Count, resultat.Lignes.Sum(g => g.SousReferences.Count), premiere, derniere);
    }

    private async Task<(ApercuImport Apercu, M.Resultat Resultat, UtilisateurConnecte U, ContexteLigne C)> AnalyserAsync(
        CleCommande commande, FichierImport fichier, OptionsImport options, bool ecriture, CancellationToken ct)
    {
        var (u, c) = await saisie.ContexteAsync(commande, ecriture, ct);
        if (fichier.Contenu.Length == 0) throw new RegleMetierException("Le fichier est vide.");
        var feuille = FeuilleImport.Lire(fichier.Nom, fichier.Contenu);
        var m = options.Modele;

        M.Resultat resultat;
        var lignesExistantes = 0;
        if (ModelesImportRegles.Controler(m) is { Count: > 0 } erreurs)
            resultat = new M.Resultat([], erreurs.Select(e => new AnomalieImport(0, 0, e, true)).ToList());
        else
        {
            var articles = await donnees.ArticlesImportAsync(u.Societe, M.ValeursArticles(feuille, m), m.ReferenceImprimee, ct);
            var etat = await donnees.EtatImportAsync(u.Societe, commande, c, ct);
            lignesExistantes = etat.Lignes;
            var aLaDemande = new List<M.LigneALaDemande>();
            if (m.Type == TypeImport.Detail && m.Generation == GenerationLignes.AppelsSurExistantes)
                foreach (var n in etat.ALaDemande)
                    if (await donnees.LigneAsync(u.Societe, commande, n, ct) is { } l) aLaDemande.Add(new(n, l));
            // Unités : celles des articles, du fichier et des lignes « à la demande » dont les appels reprennent l'unité
            var tnums = await donnees.TnumsAsync(u.Societe, M.UnitesUtiles(feuille, m, articles.Values.SelectMany(x => x), aLaDemande), ct);
            var devisExiste = options.Devis is null
                || await donnees.DevisAsync(u.Societe, c.CompteGeneral, c.CompteClient, options.Devis, ct) is not null;
            var referentiel = new M.Referentiel(c, articles, tnums, etat.Adresses, aLaDemande, etat.Lignes, etat.Derniere, devisExiste,
                etat.ClientEdi, Aujourdhui);
            resultat = M.Generer(feuille, options, referentiel);
            if (resultat.Lignes.Any(g => g.Fiche.Nomenclature)) await DevelopperComposantsAsync(u, c, commande, resultat, ct);
        }

        var appeles = resultat.Lignes.Where(g => g.RangOrigine is not null)
            .GroupBy(g => g.RangOrigine!.Value).ToDictionary(x => x.Key, x => x.Sum(g => g.Ligne.Quantite ?? 0));
        var apercu = new ApercuImport(
            Feuille: Enumerable.Range(1, feuille.NombreLignes)
                .Select(i => (IReadOnlyList<string>)Enumerable.Range(1, feuille.NombreColonnes).Select(k => feuille.Texte(i, k)).ToList()).ToList(),
            NombreColonnes: feuille.NombreColonnes,
            Anomalies: [.. resultat.Anomalies.OrderBy(a => a.Ligne).ThenBy(a => a.Colonne)],
            Lignes: [.. resultat.Lignes.Select(g => Ligne(g, appeles))],
            SousReferences: resultat.Lignes.Sum(g => g.SousReferences.Count),
            LignesExistantes: lignesExistantes);
        return (apercu, resultat, u, c);
    }

    // Lignes des composants des articles composés (ComposantsImport), avec leurs anomalies et le disponible des composants
    // gérés en stock (avertissement, CTL520 ind. 63)
    private async Task DevelopperComposantsAsync(UtilisateurConnecte u, ContexteLigne c, CleCommande commande, M.Resultat resultat,
        CancellationToken ct)
    {
        var composes = resultat.Lignes.Where(g => g.Fiche.Nomenclature).ToList();
        var nomenclatures = new Dictionary<(string, string), IReadOnlyList<ComposantsImport.Nomenclature>>();
        foreach (var (article, indice) in composes.Select(g => (g.Ligne.Article, g.Ligne.Indice)).Distinct())
            nomenclatures[(article, indice)] = [.. (await donnees.NomenclatureAsync(u.Societe, article, indice, ct))
                .Select(n => new ComposantsImport.Nomenclature(n.Article, n.Indice, n.Quantite, n.AFacturer))];
        var existantes = new Dictionary<int, ComposantsImport.ExistanteComposee>();
        foreach (var n in composes.Where(g => g.RangOrigine is null && g.Ligne.LigneOrigine > 0).Select(g => g.Ligne.LigneOrigine).Distinct())
        {
            if (await donnees.LigneAsync(u.Societe, commande, n, ct) is not { } origine) continue;
            var composants = new List<LigneSaisie>();
            foreach (var k in await donnees.LignesComposantsAsync(u.Societe, commande, n, ct))
                if (await donnees.LigneAsync(u.Societe, commande, k, ct) is { } l) composants.Add(l);
            existantes[n] = new(origine, composants);
        }
        var articles = new Dictionary<(string, string), ArticleLigne>();
        foreach (var cle in nomenclatures.Values.SelectMany(x => x).Select(x => (x.Article, x.Indice))
                     .Concat(existantes.Values.SelectMany(e => e.Composants).Select(k => (k.Article, k.Indice))).Distinct())
            if (await donnees.ArticleAsync(u.Societe, cle.Item1, cle.Item2, ct) is { } a) articles[cle] = a;
        var tnums = await donnees.TnumsAsync(u.Societe, [.. articles.Values.Select(a => a.Unite).Where(x => x != "").Distinct()], ct);

        resultat.Anomalies.AddRange(ComposantsImport.Developper(resultat.Lignes, c, nomenclatures, articles, tnums, existantes));
        foreach (var (article, indice, fiche, besoin) in ComposantsImport.BesoinsStock(resultat.Lignes))
        {
            if (LignesCommandeDb2.TypeStock(fiche, c.TypesStock) is not { } type) continue;
            var (entree, reserve) = await donnees.StockAsync(u.Societe, type, c.Depot, article, indice, ct);
            if (SaisieLignesService.Disponible(entree, reserve, besoin) is { } dispo)
                resultat.Anomalies.Add(new(0, 0, MessagesLigne.StockComposant(article, dispo, besoin), false));
        }
    }

    // Une ligne « à la demande » dont les appels importés couvrent la quantité sera soldée par le moteur des appels
    private static LigneImportee Ligne(M.LigneGeneree g, IReadOnlyDictionary<int, int> appeles)
    {
        var l = g.Ligne;
        var aLaDemande = l.Statut == StatutsLigne.ALaDemande;
        var appele = aLaDemande ? appeles.GetValueOrDefault(g.Rang) : 0;
        return new LigneImportee(g.Rang, g.LigneFichier,
            aLaDemande ? "À la demande" : g.RangOrigine is not null || l.LigneOrigine > 0 ? "Appel" : "Normale",
            g.RangOrigine, l.LigneOrigine > 0 && g.RangOrigine is null ? l.LigneOrigine : null, l.Article, l.Designation, l.Quantite ?? 0,
            l.Unite, l.PrixBrut ?? 0, l.DateLivraison, l.NumeroAppel, l.NumeroAdresse, g.SousReferences.Count,
            Soldee: aLaDemande && appele > 0 && appele >= (l.Quantite ?? 0), RangCompose: g.RangCompose);
    }
}

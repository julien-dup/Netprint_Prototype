using NetPrint.Modules.SortiesFabrication.Donnees;
using NetPrint.Modules.SortiesFabrication.Partage;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.SortiesFabrication.Services;

// =====================================================================
// Service serveur des sorties de fabrication (lot SF1 : saisie), utilisé directement par l'écran du PC et par l'API pour la
// tablette. Règles de DOS600 et du WinDev SortiesFabrication (docs/analyse-sorties-fabrication.md, § 3, 4 et 9) :
//   - chargement : OF de type 1 ou 2, non soldé, non sous-traité ; type 2 sans article géré par unités (SSCC) ;
//   - type 1 : date (pas après aujourd'hui), quantité, partiel / définitif, observation ; cumul ≤ commandé + tolérance ;
//   - type 2 : par article, date dans la période de stock ouverte et pas après aujourd'hui, pas d'inventaire en cours,
//     jusqu'à 5 répartitions (quantité, dépôt existant, quarantaine si le lot est bloqué, emplacement existant si le type de
//     stock est géré par emplacement) ; un article sans quantité n'est pas enregistré.
// Écarts voulus avec le WinDev : toutes les erreurs sont rendues ensemble ; verrou posé le temps de l'écriture seulement
// (empreintes contrôlées) ; une répartition sans quantité est ignorée ; dates futures refusées (DOS600).
// SF2 : production déclarée (POPT01, confirmation « forçable ») et ventilation du surplus (POPT07, proposition renvoyée à
// l'écran, rien n'est écrit). Hors SF2 : caisses (DOS008) en SF3.
// =====================================================================
internal sealed class SortiesFabricationService(IUtilisateurCourant utilisateur, SortiesFabricationDb2 db) : ISortiesFabrication
{
    public async Task<SessionAtelier> SessionAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return new SessionAtelier(u.Profil, u.Societe, u.NomSociete, u.CompteGeneral);
    }

    public async Task<IReadOnlyList<OfTrouve>> RechercherOfsAsync(RechercheOfs criteres, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await using var cnx = await db.OuvrirAsync(ct);
        return await db.RechercherOfsAsync(cnx, u.Societe, criteres, ct);
    }

    public async Task<OfSortie> ChargerAsync(int numero, string cle, bool avecSoldes, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        cle = (cle ?? "").Trim().ToUpperInvariant();
        await using var cnx = await db.OuvrirAsync(ct);
        var p = await db.ParametresAsync(cnx, u.Societe, ct);
        var of = await ControlerOfAsync(cnx, u.Societe, numero, cle, ct);

        var avertissement = await db.DetenteurVerrouAsync(cnx, u.Societe, numero, cle, ct) is { } detenteur
                            && !detenteur.Equals(u.Profil, StringComparison.OrdinalIgnoreCase)
            ? $"L'OF est en cours de modification par {detenteur} : l'enregistrement sera refusé tant qu'il n'est pas libéré."
            : "";
        var depots = (await db.DepotsAsync(cnx, u.Societe, ct)).Select(d => new DepotSortie(d.Code, d.Libelle, d.Type)).ToList();

        var lignes = new List<LigneOfSortie>();
        if (of.Type == 2)
        {
            var types = await db.TypesStockAsync(cnx, u.Societe, ct);
            var lot = SortiesFabricationDb2.Lot(numero, cle);
            foreach (var l in await db.LignesAsync(cnx, u.Societe, numero, cle, avecSoldes, 0m, 0m, ct))
            {
                var typeStock = ReglesSorties.TypeStock(p, l.TypeArticle, l.TypeFacturation);
                var parEmplacement = l.GereEnStock && types.TryGetValue(typeStock, out var ts) && ts.ParEmplacement;
                // Poids et emballage : ceux du lot de l'OF au dépôt principal, sinon ceux de l'article (anomalie A4 du WinDev)
                var (poidsLot, emballageLot) = l.GereEnStock && typeStock != ""
                    ? await db.LotAsync(cnx, u.Societe, typeStock, p.DepotPrincipal, l.Article, l.Indice, lot, ct)
                    : (0m, 0);
                lignes.Add(new LigneOfSortie(
                    l.Ligne, l.Article, l.Indice, l.Designation, l.ReferenceImpression, l.QuantiteAFabriquer, l.DejaFabrique, l.Commande,
                    l.CleCommande, l.QuantiteAffectee, l.Soldee, l.GereEnStock, parEmplacement, typeStock,
                    DepotPropose: l.GereEnStock ? (l.DepotLigne != 0 ? l.DepotLigne : p.DepotPrincipal) : 0,
                    EmplacementPropose: parEmplacement ? p.EmplacementDefaut : "",
                    EmballagePar: emballageLot != 0 ? emballageLot : l.EmballageArticle,
                    PoidsUnitaire: poidsLot != 0 ? poidsLot : l.PoidsArticle,
                    l.MoisDlu));
            }
            if (lignes.Count == 0)
                throw new SortieRefuseeException(avecSoldes
                    ? "Aucun article à fabriquer sur cet OF."
                    : "Aucun article à fabriquer non soldé sur cet OF (cochez « Avec les articles soldés » pour les voir).");
        }

        return new OfSortie(numero, cle, of.Type, of.Designation, of.Client, of.QuantiteCommandee, of.Tolerance, of.QuantiteFabriquee,
            of.QuantiteLivree, p.SolderParDefaut, lignes, depots, avertissement);
    }

    public async Task<ResultatSaisieSorties> EnregistrerAsync(SaisieSorties saisie, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var cle = (saisie.Cle ?? "").Trim().ToUpperInvariant();
        var erreurs = new List<ErreurSaisieSortie>();
        var aujourdhui = DateOnly.FromDateTime(DateTime.Today);

        EcritureSorties ecriture;
        await using (var cnx = await db.OuvrirAsync(ct))
        {
            var p = await db.ParametresAsync(cnx, u.Societe, ct);
            var of = await ControlerOfAsync(cnx, u.Societe, saisie.Numero, cle, ct);

            if (of.Type == 1)
            {
                // ---------- Type 1 (SPCTL de DOS600) ----------
                var quantite = saisie.Quantite ?? 0;
                if (saisie.Date is not { } date) erreurs.Add(new(0, 0, "La date doit être renseignée."));
                else if (date > aujourdhui) erreurs.Add(new(0, 0, "La date ne peut pas être postérieure à aujourd'hui."));
                if (quantite <= 0) erreurs.Add(new(0, 0, "La quantité doit être renseignée."));
                else if (quantite > LimitesSaisieSorties.QuantiteMaximum) erreurs.Add(new(0, 0, "La quantité est trop grande."));
                else if (ReglesSorties.DepasseCommande(of.QuantiteCommandee, of.Tolerance, of.QuantiteFabriquee, quantite))
                    erreurs.Add(new(0, 0, $"Le cumul fabriqué ({of.QuantiteFabriquee + quantite:#,##0}) dépasse la quantité commandée "
                                          + $"plus la tolérance ({of.QuantiteCommandee + of.Tolerance:#,##0})."));
                if (erreurs.Count > 0) return Refus(erreurs);
                ecriture = new EcritureSorties(u.Societe, u.Profil, saisie.Numero, cle, of, p, [],
                    new SortieType1(saisie.Date!.Value, quantite, saisie.Definitif, (saisie.Observation ?? "").Trim(),
                        saisie.EmpreinteQuantiteFabriquee));
            }
            else
            {
                // ---------- Type 2 (CtrlValidCrea du WinDev) ----------
                var aSaisir = saisie.Lignes.Where(l => l.Total != 0 || l.Solder).ToList();
                if (aSaisir.Count == 0) return Refus([new(0, 0, "Aucune quantité saisie.")]);

                var (prixDevis, quantiteDevis) = p.Valoriser && p.ModeValorisation.Trim() == "2"
                    ? await db.DevisAsync(cnx, u.Societe, of, ct)
                    : (0m, 0m);
                var lignes = (await db.LignesAsync(cnx, u.Societe, saisie.Numero, cle, avecSoldes: true, prixDevis, quantiteDevis, ct))
                    .ToDictionary(l => l.Ligne);
                var types = await db.TypesStockAsync(cnx, u.Societe, ct);
                var depots = (await db.DepotsAsync(cnx, u.Societe, ct)).ToDictionary(d => d.Code);
                var lotBloqueOf = await db.LotBloqueAsync(cnx, u.Societe, saisie.Numero, cle, null, null, ct);

                var aEcrire = new List<LigneAEcrire>();
                var aConfirmer = new List<string>();
                var ventilations = new List<VentilationSurplus>();
                foreach (var s in aSaisir)
                {
                    if (!lignes.TryGetValue(s.Ligne, out var l))
                    {
                        erreurs.Add(new(s.Ligne, 0, "Cet article n'est plus dans les articles à fabriquer de l'OF : rechargez l'OF."));
                        continue;
                    }
                    var nbErreurs = erreurs.Count;
                    void Erreur(int repartition, string message) => erreurs.Add(new(l.Ligne, repartition, message));

                    var typeStock = ReglesSorties.TypeStock(p, l.TypeArticle, l.TypeFacturation);
                    types.TryGetValue(typeStock, out var ts);

                    // Date : obligatoire, pas après aujourd'hui (DOS600), dans la période de stock ouverte (WinDev)
                    if (s.Date is not { } date) { Erreur(0, "La date doit être renseignée."); date = aujourdhui; }
                    else if (date > aujourdhui) Erreur(0, "La date ne peut pas être postérieure à aujourd'hui.");
                    else if (l.GereEnStock && ts?.Debut is { } debut && (date < debut || date > ts.Fin))
                        Erreur(0, $"La date est hors période ({typeStock} : {debut:MM/yyyy}).");

                    if (l.GereEnStock && typeStock != "" && await db.InventaireEnCoursAsync(cnx, u.Societe, typeStock, l.Article, l.Indice, ct))
                        Erreur(0, "Un inventaire est en cours de saisie pour cet article.");

                    var repartitions = s.Repartitions.Take(LimitesSaisieSorties.Repartitions)
                        .Select((r, i) => (Rang: i + 1, r)).Where(x => (x.r.Quantite ?? 0) != 0).ToList();
                    if (s.Repartitions.Count > LimitesSaisieSorties.Repartitions)
                        Erreur(0, $"{LimitesSaisieSorties.Repartitions} répartitions au plus par article.");
                    if (repartitions.Count == 0) Erreur(0, "Au moins une quantité doit être renseignée.");

                    var lotBloque = lotBloqueOf || await db.LotBloqueAsync(cnx, u.Societe, saisie.Numero, cle, l.Article, l.Indice, ct);
                    var sorties = new List<SortieAEcrire>();
                    foreach (var (rang, r) in repartitions)
                    {
                        var quantite = r.Quantite ?? 0;
                        if (quantite < 0) Erreur(rang, "La quantité ne peut pas être négative.");
                        else if (quantite > LimitesSaisieSorties.QuantiteMaximum) Erreur(rang, "La quantité est trop grande.");
                        var depot = 0;
                        var emplacement = "";
                        if (l.GereEnStock)
                        {
                            depot = r.Depot ?? 0;
                            if (depot == 0) Erreur(rang, "Le dépôt doit être renseigné.");
                            else if (!depots.TryGetValue(depot, out var d)) Erreur(rang, $"Le dépôt {depot} n'existe pas.");
                            else if (lotBloque && d.Type != "Q") Erreur(rang, "Lot bloqué : le dépôt doit être de type quarantaine.");

                            if (ts?.ParEmplacement == true)
                            {
                                emplacement = (r.Emplacement ?? "").Trim().ToUpperInvariant();
                                if (emplacement == "") Erreur(rang, "L'emplacement doit être renseigné.");
                                else if (emplacement.Length > LimitesSaisieSorties.Emplacement
                                         || !await db.EmplacementExisteAsync(cnx, u.Societe, emplacement, ct))
                                    Erreur(rang, $"L'emplacement {emplacement} n'existe pas.");
                            }
                        }
                        sorties.Add(new SortieAEcrire(rang, quantite, depot, emplacement, (r.Observation ?? "").Trim()));
                    }
                    if (erreurs.Count > nbErreurs) continue;

                    // Production déclarée par le pointage de l'atelier (POPT01) : écart « forçable », confirmé avant l'écriture
                    var total = sorties.Sum(x => x.Quantite);
                    if (p.ControleProductionDeclaree
                        && ReglesSorties.EcartProductionDeclaree(total,
                               await db.ProductionDeclareeAsync(cnx, u.Societe, saisie.Numero, cle, l.Article, l.Indice, ct),
                               p.ToleranceProduction) is { } ecart)
                        aConfirmer.Add($"Article {l.Article} : {ecart}");

                    // Surplus (POPT07) : ventilation proposée entre le dépôt principal et un dépôt de surplus
                    if (p.VentilerSurplus && l.GereEnStock && l.Commande != 0
                        && sorties.Where(x => x.Depot == p.DepotPrincipal).Sum(x => x.Quantite) is > 0 and var auPrincipal)
                    {
                        var dejaSorti = await db.DejaSortiAuDepotAsync(cnx, u.Societe, saisie.Numero, cle, l.Article, l.Indice,
                            p.DepotPrincipal, l.Commande, l.CleCommande, ct);
                        if (ReglesSorties.EnSurplus(l.Commande, l.QuantiteAffectee, auPrincipal, dejaSorti))
                        {
                            var autres = sorties.Select(x => x.Depot).Where(d => d != 0 && d != p.DepotPrincipal).Distinct().ToList();
                            var message = $"Article {l.Article} en surplus : {auPrincipal + dejaSorti:#,##0} au dépôt principal pour "
                                          + $"{l.QuantiteAffectee:#,##0} affecté(s) à la commande {l.Commande:00000}/{l.CleCommande}.";
                            if (autres.Count > 1)
                                aConfirmer.Add(message + " Plus de deux dépôts : pas de ventilation automatique.");
                            else
                            {
                                // Dépôt de surplus : l'autre dépôt saisi s'il est de type surplus, sinon le premier de ce type
                                var surplus = autres.Count == 1 && depots.TryGetValue(autres[0], out var autre) && autre.Type == "S"
                                    ? autres[0]
                                    : depots.Values.Where(d => d.Type == "S").Select(d => d.Code).FirstOrDefault();
                                List<RepartitionSortie> proposition = surplus == 0
                                    ? []
                                    : ReglesSorties.VentilationSurplus(s.Repartitions, p.DepotPrincipal, surplus, l.QuantiteAffectee, dejaSorti);
                                if (surplus == 0) Erreur(0, message + " Aucun dépôt de type surplus pour la ventilation.");
                                else if (proposition.Count > LimitesSaisieSorties.Repartitions)
                                    Erreur(0, message + $" La ventilation donne plus de {LimitesSaisieSorties.Repartitions} répartitions : répartissez vous-même.");
                                else ventilations.Add(new VentilationSurplus(l.Ligne, message, proposition));
                            }
                            if (erreurs.Count > nbErreurs) continue;
                        }
                    }

                    // Prix d'entrée trop grand : enregistré à 0 comme le WinDev, mais signalé AVANT l'enregistrement (A10, Julien 03/12)
                    var prixBrut = l.GereEnStock ? ReglesSorties.PrixEntreeBrut(p, l.Valorisation) : 0m;
                    if (prixBrut > ReglesSorties.PrixMaximum)
                        aConfirmer.Add($"Article {l.Article} : prix d'entrée en stock calculé {prixBrut:#,##0.00} trop grand "
                                       + "(99 999,9999 au plus) : il sera enregistré à 0.");

                    aEcrire.Add(new LigneAEcrire(l, date, typeStock,
                        PeriodeStock: ts is null ? 0 : ts.Annee % 100 * 100 + ts.Mois,
                        s.Solder, s.EmballagePar ?? 0, s.PoidsUnitaire ?? 0m,
                        Prix: l.GereEnStock ? ReglesSorties.PrixEntree(p, l.Valorisation) : 0m,
                        sorties, s.EmpreinteDejaFabrique));
                }
                if (erreurs.Count > 0) return Refus(erreurs);
                // Surplus : rien n'est écrit, la proposition est appliquée à l'écran puis la saisie renvoyée (FEN_SaisieSurplus « V »)
                if (ventilations.Count > 0) return new ResultatSaisieSorties([], 0, [], [], ventilations);
                if (aConfirmer.Count > 0 && !saisie.Confirme) return new ResultatSaisieSorties([], 0, [], aConfirmer);
                ecriture = new EcritureSorties(u.Societe, u.Profil, saisie.Numero, cle, of, p, aEcrire, null);
            }
        }

        var avertissements = await db.EcrireAsync(ecriture, ct);
        var nombre = ecriture.Type1 is not null ? 1 : ecriture.Lignes.Sum(l => l.Sorties.Count);
        return new ResultatSaisieSorties([], nombre, avertissements, []);

        static ResultatSaisieSorties Refus(List<ErreurSaisieSortie> erreurs) => new(erreurs, 0, [], []);
    }

    // ---------- Modification (lot SF4 : InitModification, CtrlValidModif, ValidationModification du WinDev) ----------

    public async Task<OfSortie> ChargerModificationAsync(int numero, string cle, bool avecSoldes, CancellationToken ct = default)
    {
        cle = (cle ?? "").Trim().ToUpperInvariant();
        OfSortie charge;
        try
        {
            charge = await ChargerAsync(numero, cle, avecSoldes, ct);
        }
        catch (SortieRefuseeException ex) when (ex.Message.StartsWith("Aucun article", StringComparison.Ordinal))
        {
            throw new SortieRefuseeException(avecSoldes
                ? "Aucune sortie à modifier sur cet OF."
                : "Aucune sortie à modifier sur cet OF (cochez « Avec les articles soldés » pour voir celles des articles soldés).");
        }
        if (charge.Type != 2)
            throw new SortieRefuseeException("La modification ne concerne que les sorties des OF de mise en stock (comme l'ancienne application).");

        var u = await utilisateur.ExigerAsync();
        await using var cnx = await db.OuvrirAsync(ct);
        var types = await db.TypesStockAsync(cnx, u.Societe, ct);
        var parLigne = charge.Lignes.ToDictionary(l => l.Ligne);
        var faites = (await db.SortiesFaitesAsync(cnx, null, u.Societe, numero, cle, ct))
            .Where(s => parLigne.ContainsKey(s.Ligne))
            .Select(s => s with { Modifiable = DansLaPeriode(s.Date, types.GetValueOrDefault(parLigne[s.Ligne].TypeStock)) })
            .ToList();
        if (faites.Count == 0)
            throw new SortieRefuseeException(avecSoldes
                ? "Aucune sortie à modifier sur cet OF."
                : "Aucune sortie à modifier sur cet OF (cochez « Avec les articles soldés » pour voir celles des articles soldés).");
        return charge with { Lignes = charge.Lignes.Where(l => faites.Any(s => s.Ligne == l.Ligne)).ToList(), SortiesFaites = faites };
    }

    // Sortie modifiable : date valide et dans la période de stock ouverte du type de stock de l'article (sans période : oui)
    private static bool DansLaPeriode(DateOnly date, TypeStockSorties? ts) =>
        date != DateOnly.MinValue && (ts?.Debut is not { } debut || (date >= debut && date <= ts.Fin));

    public async Task<ResultatSaisieSorties> EnregistrerModificationAsync(ModificationSorties modification, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var cle = (modification.Cle ?? "").Trim().ToUpperInvariant();
        var numero = modification.Numero;
        var erreurs = new List<ErreurSaisieSortie>();
        var aujourdhui = DateOnly.FromDateTime(DateTime.Today);

        EcritureModification ecriture;
        await using (var cnx = await db.OuvrirAsync(ct))
        {
            var p = await db.ParametresAsync(cnx, u.Societe, ct);
            var of = await ControlerOfAsync(cnx, u.Societe, numero, cle, ct);
            if (of.Type != 2)
                throw new SortieRefuseeException("La modification ne concerne que les sorties des OF de mise en stock.");
            var lignes = (await db.LignesAsync(cnx, u.Societe, numero, cle, avecSoldes: true, 0m, 0m, ct)).ToDictionary(l => l.Ligne);
            var types = await db.TypesStockAsync(cnx, u.Societe, ct);
            var depots = (await db.DepotsAsync(cnx, u.Societe, ct)).ToDictionary(d => d.Code);
            var lotBloqueOf = await db.LotBloqueAsync(cnx, u.Societe, numero, cle, null, null, ct);
            var lot = SortiesFabricationDb2.Lot(numero, cle);

            var aEcrire = new List<LigneAModifier>();
            foreach (var m in modification.Lignes)
            {
                if (!lignes.TryGetValue(m.Ligne, out var l))
                {
                    erreurs.Add(new(m.Ligne, 0, "Cet article n'est plus dans les articles à fabriquer de l'OF : rechargez l'OF."));
                    continue;
                }
                var changees = m.Sorties.Select((s, i) => (Rang: i + 1, s)).Where(x => x.s.Changee).ToList();
                if (changees.Count == 0 && m.Solder == l.Soldee) continue;

                var nbErreurs = erreurs.Count;
                void Erreur(int rang, string message) => erreurs.Add(new(l.Ligne, rang, message));
                var typeStock = ReglesSorties.TypeStock(p, l.TypeArticle, l.TypeFacturation);
                types.TryGetValue(typeStock, out var ts);
                var parEmplacement = l.GereEnStock && ts?.ParEmplacement == true;

                if (changees.Count > 0 && l.GereEnStock && typeStock != ""
                    && await db.InventaireEnCoursAsync(cnx, u.Societe, typeStock, l.Article, l.Indice, ct))
                    Erreur(0, "Un inventaire est en cours de saisie pour cet article.");
                var lotBloque = lotBloqueOf || await db.LotBloqueAsync(cnx, u.Societe, numero, cle, l.Article, l.Indice, ct);

                var sorties = new List<SortieAModifier>();
                foreach (var (rang, s) in changees)
                {
                    var o = s.Origine;
                    if (!o.Modifiable) { Erreur(rang, "Sortie hors de la période de stock ouverte : elle ne peut plus être modifiée."); continue; }
                    var quantite = s.Quantite ?? 0;
                    if (s.Date is not { } date) { Erreur(rang, "La date doit être renseignée."); continue; }
                    if (date > aujourdhui) Erreur(rang, "La date ne peut pas être postérieure à aujourd'hui.");
                    else if (!DansLaPeriode(date, ts)) Erreur(rang, $"La date doit être dans la période de stock ouverte ({typeStock} : {ts?.Debut:MM/yyyy}).");
                    if (quantite < 0) Erreur(rang, "La quantité ne peut pas être négative (0 pour supprimer la sortie).");
                    else if (quantite > LimitesSaisieSorties.QuantiteMaximum) Erreur(rang, "La quantité est trop grande.");

                    var depot = o.Depot;
                    var emplacement = o.Emplacement;
                    if (l.GereEnStock && quantite != 0)
                    {
                        depot = s.Depot ?? 0;
                        if (depot == 0) Erreur(rang, "Le dépôt doit être renseigné.");
                        else if (!depots.TryGetValue(depot, out var d)) Erreur(rang, $"Le dépôt {depot} n'existe pas.");
                        else if (lotBloque && d.Type != "Q") Erreur(rang, "Lot bloqué : le dépôt doit être de type quarantaine.");
                        if (parEmplacement)
                        {
                            emplacement = (s.Emplacement ?? "").Trim().ToUpperInvariant();
                            if (emplacement == "") Erreur(rang, "L'emplacement doit être renseigné.");
                            else if (emplacement.Length > LimitesSaisieSorties.Emplacement
                                     || !await db.EmplacementExisteAsync(cnx, u.Societe, emplacement, ct))
                                Erreur(rang, $"L'emplacement {emplacement} n'existe pas.");
                        }
                    }
                    if (erreurs.Count > nbErreurs) continue;

                    // Pas de stock négatif quand on baisse la quantité ou qu'on change de dépôt / d'emplacement (CtrlValidModif)
                    if (l.GereEnStock && typeStock != "")
                    {
                        var deplacee = (quantite != 0 && depot != o.Depot)
                                       || (parEmplacement && quantite != 0 && !emplacement.Equals(o.Emplacement, StringComparison.OrdinalIgnoreCase));
                        var baisse = quantite < o.Quantite;
                        if (deplacee || baisse || (parEmplacement && date != o.Date))
                        {
                            var stock = await db.StockLotAsync(cnx, u.Societe, typeStock, o.Depot, l.Article, l.Indice, lot,
                                parEmplacement ? o.Emplacement : null, ct);
                            if (stock is { } st && ((deplacee && st < o.Quantite) || (!deplacee && baisse && st + quantite - o.Quantite < 0)))
                                Erreur(rang, "Modification impossible, elle provoquerait un stock négatif.");
                        }
                        if (erreurs.Count == nbErreurs && (deplacee || baisse))
                        {
                            var controle = await db.ControlerStockAsync(cnx, u.Societe, typeStock, o.Depot, l.Article, l.Indice, lot,
                                parEmplacement ? o.Emplacement : null, o.Date, deplacee ? -o.Quantite : quantite - o.Quantite, ct);
                            if (controle == -1) Erreur(rang, "Erreur de la fonction de contrôle du stock (CTRPOSSTK / CTRPOSEMP).");
                            else if (controle > 0)
                                Erreur(rang, $"Modification impossible, elle provoquerait un stock négatif au {controle % 100:00}/{controle / 100 % 100:00}/{controle / 10000}.");
                        }
                    }
                    sorties.Add(new SortieAModifier(o, date, quantite, depot, emplacement, s.EmballagePar ?? 0, s.PoidsUnitaire ?? 0m,
                        (s.Observation ?? "").Trim()));
                }
                if (erreurs.Count > nbErreurs) continue;
                aEcrire.Add(new LigneAModifier(l, typeStock, m.Solder, sorties, m.EmpreinteDejaFabrique));
            }
            if (erreurs.Count > 0) return Refus(erreurs);
            if (aEcrire.Count == 0) return Refus([new(0, 0, "Aucune modification.")]);
            ecriture = new EcritureModification(u.Societe, u.Profil, numero, cle, of, p, aEcrire);
        }

        var avertissements = await db.ModifierAsync(ecriture, ct);
        return new ResultatSaisieSorties([], ecriture.Lignes.Sum(l => l.Sorties.Count), avertissements, []);

        static ResultatSaisieSorties Refus(List<ErreurSaisieSortie> erreurs) => new(erreurs, 0, [], []);
    }

    // ---------- Modification SSCC (lot SF5 : FEN_ModificationSSCC du WinDev) ----------

    public async Task<UnitesOf> ChargerUnitesAsync(int numero, string cle, string article, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        cle = (cle ?? "").Trim().ToUpperInvariant();
        await using var cnx = await db.OuvrirAsync(ct);
        var p = await db.ParametresAsync(cnx, u.Societe, ct);
        var of = await ControlerOfUnitesAsync(cnx, u.Societe, numero, cle, ct);
        var unites = (await db.UnitesAsync(cnx, u.Societe, numero, cle, article ?? "", null, ct))
            .Select(x => x.Unite with { TypeStock = ReglesSorties.TypeStock(p, x.TypeArticle, x.TypeFacturation) })
            .ToList();
        if (unites.Count == 0) throw new SortieRefuseeException("Il n'y a pas de SSCC pour cet OF.");
        return new UnitesOf(numero, cle, of.Designation, of.Client, unites);
    }

    public async Task<ResultatSaisieSorties> EnregistrerUnitesAsync(ModificationUnites modification, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var cle = (modification.Cle ?? "").Trim().ToUpperInvariant();
        var numero = modification.Numero;
        var erreurs = new List<ErreurSaisieSortie>();
        var aEcrire = new List<UniteAModifier>();
        await using (var cnx = await db.OuvrirAsync(ct))
        {
            await ControlerOfUnitesAsync(cnx, u.Societe, numero, cle, ct);
            var lot = SortiesFabricationDb2.Lot(numero, cle);
            for (var i = 0; i < modification.Unites.Count; i++)
            {
                var m = modification.Unites[i];
                if (!m.Changee) continue;
                var rang = i + 1;
                var o = m.Origine;
                var nbErreurs = erreurs.Count;
                void Erreur(string message) => erreurs.Add(new(rang, 0, $"Unité {o.Sscc} : {message}"));

                if (!o.Modifiable) { Erreur("seules les unités fabriquées ou en stock se modifient."); continue; }
                var quantite = m.Annuler ? 0m : m.Quantite ?? 0m;
                if (!m.Annuler && quantite <= 0)
                {
                    Erreur("la quantité ne doit pas être égale à 0 (cochez « Annuler » pour annuler l'unité).");
                    continue;
                }

                // Parcours de l'unité cohérent (Controle / ParcoursSSCC), puis pas de stock négatif sur chaque position occupée
                var (motif, etapes) = await db.ParcoursUniteAsync(cnx, u.Societe, numero, cle, o, o.Quantite, ct);
                if (motif is not null) { Erreur("modification impossible, " + motif); continue; }
                var variation = m.Annuler ? -o.Quantite : quantite - o.Quantite;
                if (variation < 0)
                    foreach (var etape in etapes)
                    {
                        var controle = await db.ControlerEmplacementUniteAsync(cnx, u.Societe, o.TypeStock, o.Article, o.Indice, lot, etape, variation, ct);
                        if (controle == -1) { Erreur("erreur de la fonction CTRPOSEMP."); break; }
                        // Sur une position quittée, un stock négatif après le départ de l'unité ne lui est pas imputable (WinDev)
                        if (controle > 0 && (etape.DateDepart == 0 || controle < etape.DateDepart))
                        {
                            Erreur($"modification impossible, elle provoquerait un stock négatif au {controle % 100:00}/{controle / 100 % 100:00}/{controle / 10000} "
                                   + $"(dépôt {etape.Depot}, emplacement {etape.Emplacement}).");
                            break;
                        }
                    }
                if (erreurs.Count > nbErreurs) continue;
                aEcrire.Add(new UniteAModifier(o, m.Annuler, quantite, etapes));
            }
        }
        if (erreurs.Count > 0) return new ResultatSaisieSorties(erreurs, 0, [], []);
        if (aEcrire.Count == 0) return new ResultatSaisieSorties([new(0, 0, "Aucune unité à annuler ou à modifier.")], 0, [], []);

        var avertissements = await db.ModifierUnitesAsync(new EcritureUnites(u.Societe, u.Profil, numero, cle, aEcrire), ct);
        return new ResultatSaisieSorties([], aEcrire.Count, avertissements, []);
    }

    // Contrôles de l'OF pour la modification SSCC (Controle du WinDev, action 3) : OF de mise en stock, non soldé, non sous-traité
    private async Task<EnteteOf> ControlerOfUnitesAsync(System.Data.Odbc.OdbcConnection cnx, int societe, int numero, string cle, CancellationToken ct)
    {
        if (numero <= 0) throw new SortieRefuseeException("Le n° d'OF doit être renseigné.");
        if (cle == "") throw new SortieRefuseeException("La clé de l'OF doit être renseignée.");
        var of = await db.EnteteAsync(cnx, null, societe, numero, cle, ct)
                 ?? throw new SortieRefuseeException($"L'OF {numero:00000}/{cle} n'existe pas.");
        if (of.Type != 2) throw new SortieRefuseeException("L'OF doit être un dossier de mise en stock.");
        if (of.Solde) throw new SortieRefuseeException("L'OF est soldé.");
        if (of.SousTraite) throw new SortieRefuseeException("Modification interdite sur cet OF (dossier sous-traité).");
        return of;
    }

    // Contrôles de l'OF (Controle du WinDev, ENDRT1 de DOS600) : refus par SortieRefuseeException
    private async Task<EnteteOf> ControlerOfAsync(System.Data.Odbc.OdbcConnection cnx, int societe, int numero, string cle, CancellationToken ct)
    {
        if (numero <= 0) throw new SortieRefuseeException("Le n° d'OF doit être renseigné.");
        if (cle == "") throw new SortieRefuseeException("La clé de l'OF doit être renseignée.");
        var of = await db.EnteteAsync(cnx, null, societe, numero, cle, ct)
                 ?? throw new SortieRefuseeException($"L'OF {numero:00000}/{cle} n'existe pas.");
        if (of.Type is not (1 or 2)) throw new SortieRefuseeException("Ce dossier n'est pas un OF (fabrication client ou mise en stock).");
        if (of.Solde) throw new SortieRefuseeException("L'OF est soldé.");
        if (of.SousTraite) throw new SortieRefuseeException("Sortie de fabrication interdite sur cet OF (dossier sous-traité).");
        if (of.Type == 2 && await db.ArticleParUnitesAsync(cnx, societe, numero, cle, ct))
            throw new SortieRefuseeException("Cet OF a des articles gérés par unités (SSCC) : sorties à déclarer par l'application des unités.");
        return of;
    }
}

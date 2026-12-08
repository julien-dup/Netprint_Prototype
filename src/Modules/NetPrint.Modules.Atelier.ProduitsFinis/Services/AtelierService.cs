using System.Data.Odbc;
using NetPrint.Modules.Atelier.ProduitsFinis.Donnees;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Noyau.Societes;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Services;

// =====================================================================
// Service serveur de la tablette « Produits finis » (IAtelier), appelé par l'API du module. Session d'atelier exigée
// (connexion par USERS_TAB, claim « poste » = « atelier ») ; les droits AUTO_* sont relus et contrôlés à chaque appel.
// =====================================================================
internal sealed class AtelierService(AtelierDb2 db, IUtilisateurCourant utilisateur, ISocietes societes) : IAtelier
{
    public async Task<SessionAtelier> SessionAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        var depot = await DepotReceptionAsync(db, cnx, u.Societe, ct);
        var nomDepot = depot == 0 ? "" : await db.NomDepotAsync(cnx, u.Societe, depot, ct);
        var nomSociete = u.NomSociete != "" ? u.NomSociete : await societes.LireNomAsync(u.Societe, ct) ?? "";
        return new SessionAtelier(compte.Login, compte.Nom, u.Societe, nomSociete, depot, nomDepot, compte.Droits);
    }

    public async Task<FicheUnite> FicheUniteAsync(string sscc, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        sscc = (sscc ?? "").Trim();
        if (sscc == "") throw new RefusAtelierException("L'unité doit être saisie.");
        await using var cnx = await db.OuvrirAsync(ct);
        ExigerUnDe(await CompteAsync(cnx, u, ct), DroitsAtelier.Consultation, DroitsAtelier.RangementLog, DroitsAtelier.EnvoiLog,
            DroitsAtelier.GroupeRef);
        return await db.FicheAsync(cnx, u.Societe, sscc, ct) ?? throw new RefusAtelierException("Unité inexistante.", sscc);
    }

    public async Task<IReadOnlyList<UniteControlee>> ControlerAsync(ControleUnites controle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var sscc = Nettoyer(controle.Sscc);
        var droit = ControlesUnites.Droit(controle.Type)
                    ?? throw new RefusAtelierException($"Type de contrôle « {controle.Type} » inconnu.");
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), droit);
        return await ControlerAsync(cnx, u.Societe, controle with { Sscc = sscc }, ct);
    }

    // Déclaration de fabrication (GRAGenereSortieFab) : mêmes contrôles que le scan (type MES), un seul article d'un seul OF ;
    // dépôt principal, emplacement de mise en stock et type de stock des produits finis : paramètres de la société
    public async Task<DeclarationFaite> DeclarerFabricationAsync(DeclarationFabrication declaration, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var sscc = Nettoyer(declaration.Sscc);
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsAtelier.DeclarationFab);
        var unites = await ControlerAsync(cnx, u.Societe, new ControleUnites(sscc, TypesControle.DeclarationFab), ct);
        if (ReglesDeclaration.Refus(unites) is { } refus) throw new RefusAtelierException(refus.Message, refus.Sscc);

        var depot = int.TryParse(await db.ParametreAsync(cnx, u.Societe, ParametresAtelier.DepotPrincipal, ct), out var d) ? d : 0;
        if (depot <= 0) throw new RefusAtelierException(NonParametre(ParametresAtelier.DepotPrincipal, "dépôt principal"));
        var typeStock = await db.ParametreAsync(cnx, u.Societe, ParametresAtelier.TypeStockProduitsFinis, ct)
                        ?? throw new RefusAtelierException(NonParametre(ParametresAtelier.TypeStockProduitsFinis, "type de stock des produits finis"));
        var emplacement = await db.ParametreAsync(cnx, u.Societe, ParametresAtelier.EmplacementMiseEnStock, ct) ?? "";

        var p = unites[0];
        var ecrite = await db.DeclarerFabricationAsync(cnx, new DeclarationAEcrire(
            u.Societe, compte.Login, p.NumeroOf, p.CleOf, p.Article, p.Indice, [.. unites.Select(x => x.Sscc)], declaration.ASolder,
            depot, emplacement.Trim(), typeStock.Trim()), ct);
        return new DeclarationFaite(p.NumeroOf, p.CleOf, p.Article, p.Indice, unites.Count, ecrite.Quantite, ecrite.NumeroSortie,
            ecrite.Soldee, ecrite.Avertissements);
    }

    // Consultation d'une référence (getEmplacementsArticle) : lignes de stock produits finis, et leurs unités
    public async Task<StockReference> StockReferenceAsync(string article, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        article = (article ?? "").Trim();
        if (article == "") throw new RefusAtelierException("La référence doit être saisie.");
        if (article.Length > ReglesConsultation.LongueurArticle)
            throw new RefusAtelierException($"La référence fait au plus {ReglesConsultation.LongueurArticle} caractères.");
        await using var cnx = await db.OuvrirAsync(ct);
        Exiger(await CompteAsync(cnx, u, ct), DroitsAtelier.Consultation);
        var typeStock = await db.ParametreAsync(cnx, u.Societe, ParametresAtelier.TypeStockProduitsFinis, ct)
                        ?? throw new RefusAtelierException(NonParametre(ParametresAtelier.TypeStockProduitsFinis, "type de stock des produits finis"));
        var lignes = await db.LignesStockAsync(cnx, u.Societe, typeStock.Trim(), article, ct);
        if (lignes.Count == 0) throw new RefusAtelierException("Article inexistant ou non trouvé en stock.");
        var unites = await db.UnitesStockAsync(cnx, u.Societe, article, ct);
        var principal = await EntierAsync(cnx, u.Societe, ParametresAtelier.DepotPrincipal, ct);
        var surplus = await EntierAsync(cnx, u.Societe, ParametresAtelier.DepotSurplus, ct);
        var p = lignes[0];
        return new StockReference(article, p.Designation, p.RefImprime, p.Client, principal, surplus,
            [.. lignes.Select(l => new StockEmplacement(l.Depot, l.NomDepot, l.Lot, l.Indice, l.Emplacement, l.Quantite, l.NombreUnites,
                [.. unites[(l.Depot, l.Emplacement, l.NumeroOf, l.CleOf, l.Indice)]]))]);
    }

    // Consultation d'un emplacement (getUnitesEmplacements) : la saisie est le début du code
    public async Task<ContenuEmplacement> ContenuEmplacementAsync(string emplacement, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        emplacement = (emplacement ?? "").Trim();
        if (emplacement == "") throw new RefusAtelierException("L'emplacement doit être saisi.");
        if (emplacement.Length > ReglesConsultation.LongueurEmplacement)
            throw new RefusAtelierException($"L'emplacement fait au plus {ReglesConsultation.LongueurEmplacement} caractères.");
        await using var cnx = await db.OuvrirAsync(ct);
        ExigerUnDe(await CompteAsync(cnx, u, ct), DroitsAtelier.Consultation, DroitsAtelier.RangementLog);
        var unites = await db.UnitesEmplacementAsync(cnx, u.Societe, emplacement, ReglesConsultation.MaximumUnitesEmplacement, ct);
        if (unites.Count == 0) throw new RefusAtelierException("Emplacement vide ou non trouvé.");
        var limite = unites.Count > ReglesConsultation.MaximumUnitesEmplacement;
        return new ContenuEmplacement(emplacement, [.. unites.Take(ReglesConsultation.MaximumUnitesEmplacement)], limite);
    }

    // Réédition de l'étiquette (GRAediteEtiquetteSSCC) : unité existante ; profil d'impression de l'opérateur, sinon de la société
    public async Task<string> ReediterEtiquetteAsync(string sscc, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        sscc = (sscc ?? "").Trim();
        if (sscc == "") throw new RefusAtelierException("L'unité doit être saisie.");
        if (sscc.Length > ReglesConsultation.LongueurSscc) throw new RefusAtelierException($"Unité {sscc} trop longue pour l'étiquette.", sscc);
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsAtelier.Consultation);
        if (await db.PremierAbsentAsync(cnx, u.Societe, [sscc], ct) is not null)
            throw new RefusAtelierException("Unité inexistante.", sscc);
        var profil = await db.ParametreAsync(cnx, u.Societe, ParametresAtelier.ProfilImpression, ct, compte.Login) ?? "";
        if (!await db.ReediterEtiquetteAsync(cnx, u.Societe, sscc, profil, ct))
            throw new RefusAtelierException("Erreur lors de l'appel de l'édition : réessayez ou prévenez le service informatique.", sscc);
        return $"Étiquette de l'unité {sscc} envoyée.";
    }

    private async Task<int> EntierAsync(OdbcConnection cnx, int societe, string cle, CancellationToken ct) =>
        int.TryParse(await db.ParametreAsync(cnx, societe, cle, ct), out var n) ? n : 0;

    // ---------- Lot T3 : rangement et transferts ----------

    public async Task<EmplacementAtelier> EmplacementAsync(string code, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await using var cnx = await db.OuvrirAsync(ct);
        await CompteAsync(cnx, u, ct);
        return await EmplacementExistantAsync(cnx, u.Societe, code, ct);
    }

    public async Task<IReadOnlyList<DepotAtelier>> DepotsAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await using var cnx = await db.OuvrirAsync(ct);
        await CompteAsync(cnx, u, ct);
        var depots = await db.DepotsAsync(cnx, u.Societe, ct);
        return depots.Count > 0 ? depots : throw new RefusAtelierException("Aucun dépôt n'est proposé aux tablettes (B100F, DTABLET = O).");
    }

    public async Task<ArticlesOf> ArticlesOfAsync(string of, string article = "", string indice = "", CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var (numero, cle) = ReglesMouvements.Of(of) ?? throw new RefusAtelierException("Le n° d'OF doit être saisi (n° et clé, ex. 12345A).");
        await using var cnx = await db.OuvrirAsync(ct);
        await CompteAsync(cnx, u, ct);
        return await db.ArticlesOfAsync(cnx, u.Societe, numero, cle, (article ?? "").Trim(), (indice ?? "").Trim(), ct)
               ?? throw new RefusAtelierException((article ?? "").Trim() == "" ? "Dossier non trouvé." : "L'article n'est pas sur cet OF.");
    }

    // Stockage (fonction 5) : contrôle RAK, puis rangement des unités et des unités des palettes groupées
    public async Task<OperationAtelier> StockerAsync(MouvementEmplacement mouvement, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var sscc = Nettoyer(mouvement.Sscc);
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsAtelier.RangementLog);
        var emplacement = await EmplacementExistantAsync(cnx, u.Societe, mouvement.Emplacement, ct);
        await ControlerAsync(cnx, u.Societe, new ControleUnites(sscc, TypesControle.Stockage, emplacement.Code), ct);
        var ecrit = await db.RangerAsync(cnx, new RangementAEcrire(u.Societe, compte.Login, await TypeStockAsync(cnx, u.Societe, ct), sscc,
            emplacement.Code, AvecGroupage: true), ct);
        return await CompteRenduAsync(cnx, u.Societe, compte, ecrit, $"{ecrit.Unites} unité(s) rangée(s) en {emplacement.Formate}.");
    }

    // Rangement Kimmel (fonction 6) : toutes les unités listées de l'emplacement d'origine vers celui de destination
    public async Task<OperationAtelier> TransfererEmplacementAsync(MouvementEmplacement mouvement, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var sscc = Nettoyer(mouvement.Sscc);
        if (sscc.Count == 0) throw new RefusAtelierException("Aucune unité à transférer.");
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsAtelier.RangementLog);
        var emplacement = await EmplacementExistantAsync(cnx, u.Societe, mouvement.Emplacement, ct);
        var ecrit = await db.RangerAsync(cnx, new RangementAEcrire(u.Societe, compte.Login, await TypeStockAsync(cnx, u.Societe, ct), sscc,
            emplacement.Code, AvecGroupage: false), ct);
        return await CompteRenduAsync(cnx, u.Societe, compte, ecrit, $"{ecrit.Unites} unité(s) transférée(s) en {emplacement.Formate}.");
    }

    // Transfert de dépôt en détail (fonction 17) : dépôt d'origine géré en détail ; contrôle TRD (dont pré-BL et déstockage)
    public async Task<OperationAtelier> TransfererDepotDetailAsync(TransfertDepotDetail transfert, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var sscc = Nettoyer(transfert.Sscc);
        if (sscc.Count > ReglesMouvements.MaximumUnitesTransfert)
            throw new RefusAtelierException($"Au plus {ReglesMouvements.MaximumUnitesTransfert} unités par transfert.");
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsAtelier.TransfertSurplus);
        var (origine, destination) = await DepotsTransfertAsync(cnx, u.Societe, transfert.DepotOrigine, transfert.DepotDestination, ct);
        if (!origine.Detail) throw new RefusAtelierException($"Le dépôt {origine.Code} est géré en global : transfert par OF et article.");
        await ControlerAsync(cnx, u.Societe,
            new ControleUnites(sscc, TypesControle.TransfertDepot, DepotOrigine: origine.Code, DepotDestination: destination.Code), ct);
        var emplacementDefaut = destination.EmplacementDefaut != ""
            ? destination.EmplacementDefaut
            : await db.ParametreAsync(cnx, u.Societe, ParametresAtelier.EmplacementMiseEnStock, ct) ?? "";
        var ecrit = await db.TransfererDepotDetailAsync(cnx, new TransfertDetailAEcrire(u.Societe, compte.Login,
            await TypeStockAsync(cnx, u.Societe, ct), await CodeMouvementAsync(cnx, u.Societe, ParametresAtelier.MouvementTransfert, "TD", ct),
            sscc, origine.Code, destination, emplacementDefaut.Trim()), ct);
        return await CompteRenduAsync(cnx, u.Societe, compte, ecrit,
            $"{ecrit.Unites} unité(s) transférée(s) du dépôt {origine.Libelle} au dépôt {destination.Libelle}.");
    }

    // Transfert de dépôt en global (fonction 17) : dépôt d'origine géré en global ; saisie des palettes contrôlée
    public async Task<OperationAtelier> TransfererDepotGlobalAsync(TransfertDepotGlobal transfert, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var (numero, cle) = ReglesMouvements.Of(transfert.Of) ?? throw new RefusAtelierException("Le n° d'OF doit être saisi.");
        ExigerPalettes(transfert.Quantite, transfert.Palettes);
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsAtelier.TransfertSurplus);
        var (origine, destination) = await DepotsTransfertAsync(cnx, u.Societe, transfert.DepotOrigine, transfert.DepotDestination, ct);
        if (origine.Detail) throw new RefusAtelierException($"Le dépôt {origine.Code} est géré en détail : transfert par unités.");
        var ecrit = await db.TransfererDepotGlobalAsync(cnx, new TransfertGlobalAEcrire(u.Societe, compte.Login,
            await TypeStockAsync(cnx, u.Societe, ct), await CodeMouvementAsync(cnx, u.Societe, ParametresAtelier.MouvementTransfert, "TD", ct),
            numero, cle, transfert.Ligne, origine.Code, destination, destination.EmplacementDefaut, transfert.Quantite, transfert.Palettes), ct);
        return await CompteRenduAsync(cnx, u.Societe, compte, ecrit,
            $"{ecrit.Quantite:N0} ex. transférés du dépôt {origine.Libelle} au dépôt {destination.Libelle}.");
    }

    // Entrée simple (fonction 18) : article d'un OF, dépôt et emplacement de destination, palettes saisies
    public async Task<OperationAtelier> EntreeSimpleAsync(EntreeSimple entree, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var (numero, cle) = ReglesMouvements.Of(entree.Of) ?? throw new RefusAtelierException("Le n° d'OF doit être saisi.");
        var article = (entree.Article ?? "").Trim();
        if (article == "") throw new RefusAtelierException("L'article doit être renseigné.");
        ExigerPalettes(entree.Quantite, entree.Palettes);
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsAtelier.Destruction);
        var depot = await db.DepotAsync(cnx, u.Societe, entree.Depot, ct) ?? throw new RefusAtelierException("Le dépôt doit être renseigné.");
        var emplacement = await EmplacementExistantAsync(cnx, u.Societe, entree.Emplacement, ct);
        var ecrit = await db.EntreeSimpleAsync(cnx, new EntreeAEcrire(u.Societe, compte.Login, await TypeStockAsync(cnx, u.Societe, ct),
            await CodeMouvementAsync(cnx, u.Societe, ParametresAtelier.MouvementEntreeSimple, "ES", ct), numero, cle, article,
            (entree.Indice ?? "").Trim(), depot, emplacement.Code, entree.Quantite, entree.Palettes), ct);
        return await CompteRenduAsync(cnx, u.Societe, compte, ecrit,
            $"Entrée de {ecrit.Quantite:N0} ex. de {article} au dépôt {depot.Libelle}, emplacement {emplacement.Formate}.");
    }

    // ---------- Lot T4 : Kimmel ----------

    public async Task<IReadOnlyList<EmplacementAtelier>> EmplacementsTransitAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await using var cnx = await db.OuvrirAsync(ct);
        await CompteAsync(cnx, u, ct);
        var liste = await db.EmplacementsTransitAsync(cnx, u.Societe, ct);
        return liste.Count > 0 ? liste : throw new RefusAtelierException("Aucun emplacement de transit trouvé (STO050, ESOPT2 = O).");
    }

    // Envoi (fonction 2) : contrôle ENK de l'unité ou de la palette scannée, puis déplacement vers le transit
    public async Task<OperationAtelier> EnvoyerKimmelAsync(MouvementEmplacement mouvement, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var sscc = Nettoyer(mouvement.Sscc);
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsAtelier.EnvoiLog);
        var emplacement = await EmplacementExistantAsync(cnx, u.Societe, mouvement.Emplacement, ct);
        if (!emplacement.Transit) throw new RefusAtelierException($"L'emplacement {emplacement.Formate} n'est pas un emplacement de transit.");
        await ControlerAsync(cnx, u.Societe, new ControleUnites(sscc, TypesControle.EnvoiKimmel, emplacement.Code), ct);
        var ecrit = await db.EnvoyerKimmelAsync(cnx, new EnvoiAEcrire(u.Societe, compte.Login, await TypeStockAsync(cnx, u.Societe, ct),
            sscc, emplacement.Code), ct);
        return await CompteRenduAsync(cnx, u.Societe, compte, ecrit, $"{ecrit.Unites} unité(s) envoyée(s) en {emplacement.Formate}.");
    }

    // Réception (fonction 4) : contrôle REK des unités scannées (et des unités de leurs palettes), puis passage au dépôt de
    // réception payé / non payé
    public async Task<OperationAtelier> RecevoirKimmelAsync(ReceptionKimmel reception, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var sscc = Nettoyer(reception.Sscc);
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsAtelier.ReceptionLog);
        var paye = await EntierAsync(cnx, u.Societe, ParametresAtelier.DepotReceptionPaye, ct);
        var nonPaye = await EntierAsync(cnx, u.Societe, ParametresAtelier.DepotReceptionNonPaye, ct);
        if (nonPaye <= 0) throw new RefusAtelierException(NonParametre(ParametresAtelier.DepotReceptionNonPaye, "dépôt de réception non payé"));
        if (paye <= 0) throw new RefusAtelierException(NonParametre(ParametresAtelier.DepotReceptionPaye, "dépôt de réception payé"));
        await ControlerAsync(cnx, u.Societe, new ControleUnites(sscc, TypesControle.ReceptionKimmel), ct);
        var ecrit = await db.RecevoirKimmelAsync(cnx, new ReceptionAEcrire(u.Societe, compte.Login, await TypeStockAsync(cnx, u.Societe, ct),
            await CodeMouvementAsync(cnx, u.Societe, ParametresAtelier.MouvementTransfertLogistique, "TK", ct), sscc, paye, nonPaye), ct);
        return await CompteRenduAsync(cnx, u.Societe, compte, ecrit, $"{ecrit.Unites} unité(s) réceptionnée(s).");
    }

    // ---------- Lot T5 : palettes ----------

    public async Task<OperationAtelier> FusionnerPalettesAsync(FusionPalettes fusion, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var sscc = Nettoyer(fusion.Sscc);
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsAtelier.GroupeRef);
        await ControlerAsync(cnx, u.Societe, new ControleUnites(sscc, TypesControle.Fusion), ct);
        var ecrit = await db.FusionnerAsync(cnx, u.Societe, compte.Login, sscc, ct);
        return await CompteRenduAsync(cnx, u.Societe, compte, ecrit,
            $"{ecrit.Unites} unités fusionnées : palette {ecrit.PalettesCreees[0]} de {ecrit.Quantite:N0} ex.");
    }

    public async Task<OperationAtelier> CreerPaletteGroupeeAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsAtelier.GroupeRef);
        var ecrit = await db.CreerPaletteGroupeeAsync(cnx, u.Societe, compte.Login, ct);
        return await CompteRenduAsync(cnx, u.Societe, compte, ecrit, $"Palette groupée {ecrit.PalettesCreees[0]} créée.");
    }

    public async Task<OperationAtelier> GrouperAsync(Groupage groupage, CancellationToken ct = default)
    {
        var (u, _, cnx, palette, sscc) = await GroupageAsync(groupage, ct);
        await using (cnx)
        {
            await ControlerAsync(cnx, u.Societe, new ControleUnites([sscc], TypesControle.AjoutGroupage), ct);
            await db.GrouperAsync(cnx, u.Societe, palette, sscc, ct);
            return new OperationAtelier($"Unité {sscc} ajoutée à la palette {palette}.", [], []);
        }
    }

    public async Task<OperationAtelier> DegrouperAsync(Groupage groupage, CancellationToken ct = default)
    {
        var (u, _, cnx, palette, sscc) = await GroupageAsync(groupage, ct);
        await using (cnx)
        {
            await db.DegrouperAsync(cnx, u.Societe, palette, sscc, ct);
            return new OperationAtelier($"Unité {sscc} retirée de la palette {palette}.", [], []);
        }
    }

    public async Task<OperationAtelier> PreleverAsync(Prelevement prelevement, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var sscc = (prelevement.Sscc ?? "").Trim();
        var palette = (prelevement.PaletteGroupee ?? "").Trim();
        if (sscc == "") throw new RefusAtelierException("L'unité doit être saisie.");
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsAtelier.GroupeRef);
        await ControlerAsync(cnx, u.Societe,
            new ControleUnites([sscc], palette == "" ? TypesControle.Reconditionnement : TypesControle.PickingGroupage), ct);
        var ecrit = await db.PreleverAsync(cnx, new PrelevementAEcrire(u.Societe, compte.Login, sscc, prelevement.Quantite, palette), ct);
        var message = palette == ""
            ? $"Palette {ecrit.PalettesCreees[0]} de {ecrit.Quantite:N0} ex. reconditionnée depuis l'unité {sscc}."
            : $"Palette {ecrit.PalettesCreees[0]} de {ecrit.Quantite:N0} ex. prélevée sur l'unité {sscc} et ajoutée à la palette {palette}.";
        return await CompteRenduAsync(cnx, u.Societe, compte, ecrit, message);
    }

    // Groupage : droit, palette « G » et unité saisies ; la connexion est rendue ouverte à l'appelant
    private async Task<(UtilisateurConnecte U, CompteAtelier Compte, OdbcConnection Cnx, string Palette, string Sscc)> GroupageAsync(
        Groupage groupage, CancellationToken ct)
    {
        var u = await utilisateur.ExigerAsync();
        var palette = (groupage.PaletteGroupee ?? "").Trim();
        var sscc = (groupage.Sscc ?? "").Trim();
        if (palette == "") throw new RefusAtelierException("Le n° de palette groupée doit être saisi.");
        if (sscc == "") throw new RefusAtelierException("L'unité doit être saisie.");
        var cnx = await db.OuvrirAsync(ct);
        try
        {
            var compte = await CompteAsync(cnx, u, ct);
            Exiger(compte, DroitsAtelier.GroupeRef);
            return (u, compte, cnx, palette, sscc);
        }
        catch
        {
            await cnx.DisposeAsync();
            throw;
        }
    }

    // ---------- Lot T6 : expédition ----------

    public async Task<PreBl> PreBlAsync(int numero, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (numero <= 0) throw new RefusAtelierException("Le n° de pré-BL doit être saisi.");
        await using var cnx = await db.OuvrirAsync(ct);
        ExigerUnDe(await CompteAsync(cnx, u, ct), DroitsAtelier.SortiePrepa, DroitsAtelier.Expedition);
        return await db.PreBlAsync(cnx, u.Societe, numero, ct) ?? throw new RefusAtelierException("Pré-BL non trouvé ou déjà livré.");
    }

    public Task<OperationAtelier> PointerPreBlAsync(PointagePreBl pointage, CancellationToken ct = default) =>
        PointageAsync(pointage, depointer: false, ct);

    public Task<OperationAtelier> DepointerPreBlAsync(PointagePreBl pointage, CancellationToken ct = default) =>
        PointageAsync(pointage, depointer: true, ct);

    private async Task<OperationAtelier> PointageAsync(PointagePreBl pointage, bool depointer, CancellationToken ct)
    {
        var u = await utilisateur.ExigerAsync();
        var palette = (pointage.Palette ?? "").Trim();
        if (palette == "") throw new RefusAtelierException("La palette doit être renseignée.");
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsAtelier.SortiePrepa);
        var demande = new PointageAEcrire(u.Societe, compte.Login, await TypeStockAsync(cnx, u.Societe, ct),
            await CodeMouvementAsync(cnx, u.Societe, ParametresAtelier.MouvementPrepa, "TP", ct), pointage.PreBl, palette,
            await EmplacementParametreAsync(cnx, u.Societe, ParametresAtelier.EmplacementPreBl, "code d'emplacement du pré-BL", ct));
        var ecrit = depointer ? await db.DepointerPreBlAsync(cnx, demande, ct) : await db.PointerPreBlAsync(cnx, demande, ct);
        return await CompteRenduAsync(cnx, u.Societe, compte, ecrit,
            depointer ? $"Palette {palette} dépointée du pré-BL {pointage.PreBl}." : $"Palette {palette} pointée sur le pré-BL {pointage.PreBl}.");
    }

    public async Task<OperationAtelier> PickingPreBlAsync(PickingPreBl picking, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var sscc = (picking.Sscc ?? "").Trim();
        if (sscc == "") throw new RefusAtelierException("L'unité doit être saisie.");
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsAtelier.SortiePrepa);
        var ecrit = await db.PickingPreBlAsync(cnx, new PickingAEcrire(u.Societe, compte.Login, await TypeStockAsync(cnx, u.Societe, ct),
            await CodeMouvementAsync(cnx, u.Societe, ParametresAtelier.MouvementPrepa, "TP", ct), picking.PreBl, sscc, picking.Quantite,
            picking.Element, picking.Ligne517,
            await EmplacementParametreAsync(cnx, u.Societe, ParametresAtelier.EmplacementPreBl, "code d'emplacement du pré-BL", ct)), ct);
        var operation = await CompteRenduAsync(cnx, u.Societe, compte, ecrit,
            $"Palette {ecrit.PalettesCreees[0]} de {ecrit.Quantite:N0} ex. prélevée sur l'unité {sscc} pour le pré-BL {picking.PreBl}.");
        // L'unité d'origine change de quantité : son étiquette est rééditée, comme le PHP
        var profil = await db.ParametreAsync(cnx, u.Societe, ParametresAtelier.ProfilImpression, CancellationToken.None, compte.Login) ?? compte.Login;
        if (!await db.ReediterEtiquetteAsync(cnx, u.Societe, sscc, profil, CancellationToken.None))
            operation = operation with { Avertissements = [.. operation.Avertissements, $"Étiquette de l'unité {sscc} non rééditée."] };
        return operation;
    }

    public async Task<OperationAtelier> ChargerPreBlAsync(ChargementPreBl chargement, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var sscc = Nettoyer(chargement.Sscc);
        if (sscc.Count == 0) throw new RefusAtelierException("Au moins une unité doit être saisie.");
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        Exiger(compte, DroitsAtelier.Expedition);
        var ecrit = await db.ChargerPreBlAsync(cnx, new ChargementAEcrire(u.Societe, compte.Login, await TypeStockAsync(cnx, u.Societe, ct),
            await CodeMouvementAsync(cnx, u.Societe, ParametresAtelier.MouvementPrepa, "TP", ct), chargement.PreBl, sscc,
            await EmplacementParametreAsync(cnx, u.Societe, ParametresAtelier.EmplacementPreBl, "code d'emplacement du pré-BL", ct),
            await EmplacementParametreAsync(cnx, u.Societe, ParametresAtelier.EmplacementPrepa, "code d'emplacement de prépa", ct)), ct);
        return await CompteRenduAsync(cnx, u.Societe, compte, ecrit, $"{ecrit.Unites} palette(s) chargée(s) pour le pré-BL {chargement.PreBl}.");
    }

    public async Task<string> EditerFicheExpeditionAsync(FicheExpedition fiche, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (fiche.PreBl <= 0) throw new RefusAtelierException("Le n° de pré-BL doit être saisi.");
        await using var cnx = await db.OuvrirAsync(ct);
        var compte = await CompteAsync(cnx, u, ct);
        ExigerUnDe(compte, DroitsAtelier.SortiePrepa, DroitsAtelier.Expedition);
        var profil = await db.ParametreAsync(cnx, u.Societe, ParametresAtelier.ProfilImpression, ct, compte.Login) ?? compte.Login;
        if (!await db.EditerFicheExpeditionAsync(cnx, u.Societe, fiche.PreBl, fiche.Depot, profil))
            throw new RefusAtelierException("Erreur lors de l'appel de l'édition : réessayez ou prévenez le service informatique.");
        return "Fiche d'expédition envoyée à l'édition.";
    }

    private async Task<string> EmplacementParametreAsync(OdbcConnection cnx, int societe, string cle, string libelle, CancellationToken ct) =>
        (await db.ParametreAsync(cnx, societe, cle, ct))?.Trim() is { Length: > 0 } e
            ? e
            : throw new RefusAtelierException(NonParametre(cle, libelle));

    private async Task<EmplacementAtelier> EmplacementExistantAsync(OdbcConnection cnx, int societe, string code, CancellationToken ct)
    {
        code = (code ?? "").Trim();
        if (code == "") throw new RefusAtelierException("L'emplacement doit être saisi.");
        if (code.Length > ReglesConsultation.LongueurEmplacement)
            throw new RefusAtelierException($"L'emplacement fait au plus {ReglesConsultation.LongueurEmplacement} caractères.");
        return await db.EmplacementAsync(cnx, societe, code, ct) ?? throw new RefusAtelierException($"Emplacement {code} inexistant.");
    }

    private async Task<(DepotAtelier Origine, DepotAtelier Destination)> DepotsTransfertAsync(OdbcConnection cnx, int societe,
        int origine, int destination, CancellationToken ct)
    {
        if (origine <= 0) throw new RefusAtelierException("Le dépôt d'origine doit être renseigné.");
        if (destination <= 0) throw new RefusAtelierException("Le dépôt de destination doit être renseigné.");
        if (origine == destination) throw new RefusAtelierException("Le dépôt d'origine et le dépôt de destination doivent être différents.");
        return (await db.DepotAsync(cnx, societe, origine, ct) ?? throw new RefusAtelierException($"Dépôt {origine} inexistant."),
            await db.DepotAsync(cnx, societe, destination, ct) ?? throw new RefusAtelierException($"Dépôt {destination} inexistant."));
    }

    // Saisie des palettes : lignes complètes, et leur total égal à la quantité totale annoncée (contrôle du terminal)
    private static void ExigerPalettes(decimal quantite, IReadOnlyList<PalettesSaisies>? palettes)
    {
        palettes ??= [];
        if (ReglesMouvements.RefusPalettes(palettes) is { } refus) throw new RefusAtelierException(refus);
        if (quantite <= 0) throw new RefusAtelierException("La quantité totale doit être renseignée.");
        if (ReglesMouvements.QuantitePalettes(palettes) != quantite) throw new RefusAtelierException("La quantité totale est différente.");
    }

    private async Task<string> TypeStockAsync(OdbcConnection cnx, int societe, CancellationToken ct) =>
        (await db.ParametreAsync(cnx, societe, ParametresAtelier.TypeStockProduitsFinis, ct)
         ?? throw new RefusAtelierException(NonParametre(ParametresAtelier.TypeStockProduitsFinis, "type de stock des produits finis"))).Trim();

    private async Task<string> CodeMouvementAsync(OdbcConnection cnx, int societe, string cle, string defaut, CancellationToken ct) =>
        (await db.ParametreAsync(cnx, societe, cle, ct))?.Trim() is { Length: > 0 } code ? code : defaut;

    // Suites de l'écriture (recalculs de stock, étiquettes des palettes « P ») et compte rendu
    private async Task<OperationAtelier> CompteRenduAsync(OdbcConnection cnx, int societe, CompteAtelier compte, MouvementEcrit ecrit,
        string message)
    {
        var profil = ecrit.PalettesCreees.Count == 0
            ? ""
            : await db.ParametreAsync(cnx, societe, ParametresAtelier.ProfilImpression, CancellationToken.None, compte.Login) ?? compte.Login;
        var avertissements = await db.SuitesMouvementAsync(cnx, societe, ecrit, profil);
        return new OperationAtelier(message, ecrit.PalettesCreees, avertissements);
    }

    // Contrôle PPGcontroleSSCC : existence, puis règles du type ; unités rendues dans l'ordre du scan
    private async Task<List<UniteControlee>> ControlerAsync(OdbcConnection cnx, int societe, ControleUnites controle,
        CancellationToken ct)
    {
        var sscc = controle.Sscc.ToList();
        if (sscc.Count == 0) throw new RefusAtelierException("Au moins une unité doit être saisie.");
        if (await db.PremierAbsentAsync(cnx, societe, sscc, ct) is { } absent)
            throw new RefusAtelierException($"L'unité {absent} n'existe pas.", absent);
        // Réception Kimmel : unités des palettes « G » scannées aussi, dépôts de réception de la société
        var reception = controle.Type == TypesControle.ReceptionKimmel;
        var contexte = reception
            ? new ContexteControle(await EntierAsync(cnx, societe, ParametresAtelier.DepotReceptionPaye, ct),
                await EntierAsync(cnx, societe, ParametresAtelier.DepotReceptionNonPaye, ct))
            : ContexteControle.Vide;
        var unites = await db.UnitesAsync(cnx, societe, sscc, ct, avecGroupage: reception);
        foreach (var unite in unites)
            if (ControlesUnites.Refus(controle, unite, contexte) is { } refus)
                throw new RefusAtelierException(refus, unite.Sscc);
        // Transfert de dépôt : une unité d'un pré-BL ou d'une demande de déstockage en cours ne change pas de dépôt
        if (controle.Type == TypesControle.TransfertDepot && await db.PremiereUniteReserveeAsync(cnx, societe, sscc, ct) is { } reservee)
            throw new RefusAtelierException(
                $"L'unité {reservee} n'est pas transférable : elle fait partie d'un pré-BL ou d'une demande de déstockage.", reservee);
        // Ordre du scan ; une unité d'une palette « G » scannée suit sa palette
        return [.. unites.OrderBy(x => sscc.IndexOf(x.Sscc) is var i and >= 0 ? i * 2 : sscc.IndexOf(x.PaletteGroupee.Trim()) * 2 + 1)
            .Select(x => x.Unite)];
    }

    private static List<string> Nettoyer(IReadOnlyList<string>? sscc) =>
        [.. (sscc ?? []).Select(s => (s ?? "").Trim()).Where(s => s != "").Distinct(StringComparer.Ordinal)];

    private static string NonParametre(string cle, string libelle) =>
        $"Le {libelle} de la tablette n'est pas paramétré pour la société (paramètre {ParametresAtelier.Domaine} / {cle}).";

    // Compte de la session : il doit encore exister dans USERS_TAB
    private async Task<CompteAtelier> CompteAsync(OdbcConnection cnx, UtilisateurConnecte u, CancellationToken ct) =>
        await db.CompteAsync(cnx, u.Profil, ct)
        ?? throw new AccesAtelierRefuseException($"L'utilisateur {u.Profil} n'existe plus dans les comptes des terminaux (USERS_TAB).");

    // Un des droits suffit : la fiche d'une unité et le contenu d'un emplacement servent aussi au stockage et au rangement
    private static void ExigerUnDe(CompteAtelier compte, params string[] droits)
    {
        if (!droits.Any(compte.Droits.Contains)) Exiger(compte, droits[0]);
    }

    private static void Exiger(CompteAtelier compte, string droit)
    {
        if (!compte.Droits.Contains(droit))
            throw new AccesAtelierRefuseException(
                $"Cette fonction n'est pas autorisée à {compte.Login} ({AtelierDb2.ColonnesDroits[droit]} de USERS_TAB).");
    }

    // Dépôt de réception de la tablette (dépôt de PPGlogin) : stock non payé, sinon dépôt principal ; 0 si aucun
    internal static async Task<int> DepotReceptionAsync(AtelierDb2 db, OdbcConnection cnx, int societe, CancellationToken ct)
    {
        foreach (var cle in new[] { ParametresAtelier.DepotReceptionNonPaye, ParametresAtelier.DepotPrincipal })
            if (int.TryParse(await db.ParametreAsync(cnx, societe, cle, ct), out var depot) && depot > 0)
                return depot;
        return 0;
    }
}

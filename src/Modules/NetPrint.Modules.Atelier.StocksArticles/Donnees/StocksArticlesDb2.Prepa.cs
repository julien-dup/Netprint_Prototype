using System.Data.Odbc;
using NetPrint.Modules.Atelier.Services;
using NetPrint.Modules.Atelier.StocksArticles.Services;

namespace NetPrint.Modules.Atelier.StocksArticles.Donnees;

// =====================================================================
// Sortie de stock - Prépa (lot SA4) : generePrepa d'ArticlesController, en UNE transaction (le PHP n'en a pas), sous le verrou
// PRTLCK « DOSSIER » de chaque OF dont des unités sont déclarées, unités relues et verrouillées :
//   1. OPR015.ODQPREP += quantité des unités (somme relue) ;
//   2. unités fabriquées : A900F « TE » vers l'emplacement de préparation (dépôt principal) ; hors dépôt principal : A700F
//      « MVTTRANSFERT » S / E vers le dépôt principal ;
//   3. unités à fabriquer (statut 0), par OF et article : écriture de la déclaration du socle (ligne AB0020 de la commande de
//      l'OPR, dépôt principal, emplacement de préparation, non soldé) ;
//   4. PROD_ENTITE : statut 3, dépôt principal, emplacement de préparation, OPR et ligne d'OPR, opérateur de sortie.
// Après la validation : STOREVNAV (socle). Tables journalisées : OPR015, PROD_ENTITE, A900F, A700F, DOS010, AB0020, AB001,
// SPF010, SYN100 (scripts des lots SF et T1).
// =====================================================================

// Ligne d'OPR : article, indice, commande servie, livrée (ODLIVR = O)
internal sealed record LigneOprLue(string Article, string Indice, int Commande, string CleCommande, bool Livree);

internal sealed record PrepaAEcrire(
    int Societe, string Operateur, string TypeStock, string CodeMouvement, int Opr, LigneOprLue Ligne, int NumeroLigne,
    IReadOnlyList<string> Sscc, int Depot, string Emplacement);

internal sealed record PrepaEcrite(MouvementEcrit Mouvement, int Declarees);

internal sealed partial class StocksArticlesDb2
{
    // Ligne d'OPR ; null si elle n'existe pas
    public async Task<LigneOprLue?> LigneOprAsync(OdbcConnection cnx, int societe, int opr, int ligne, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, "SELECT ODART, ODIND, ODNCDE, ODNCLE, ODLIVR FROM {b}.OPR015 WHERE RSOC = ? AND ODNUM = ? AND ODNLIG = ?",
            ct, societe, opr, ligne);
        return await rd.ReadAsync(ct)
            ? new LigneOprLue(rd.Texte(0).Trim(), rd.Texte(1).Trim(), rd.Entier(2), rd.Texte(3).Trim(), rd.Texte(4).Trim() == "O")
            : null;
    }

    // DLU du lot de chaque unité (AL00F.PLDLU : type de stock, dépôt, article, indice, lot de l'OF) ; 0 = sans DLU
    public async Task<Dictionary<string, int>> DluAsync(OdbcConnection cnx, int societe, string typeStock, IReadOnlyList<string> sscc,
        CancellationToken ct)
    {
        var dlu = new Dictionary<string, int>(StringComparer.Ordinal);
        if (sscc.Count == 0) return dlu;
        object?[] valeurs = [typeStock, societe, .. sscc];
        await using var rd = await Lire(cnx, $"""
            SELECT a.NUMERO_SSCC, COALESCE(MAX(e.PLDLU), 0)
            FROM {"{b}"}.PROD_ENTITE a
            LEFT JOIN {"{b}"}.AL00F e ON a.SOCIETE = e.RSOC AND e.PLTSTO = ? AND e.PLDEP = a.DEPOT AND e.PLREF = a.ARTICLE
                 AND e.PLIND = a.INDICE AND e.PLLOT = DIGITS(a.NUMERO_OF) CONCAT a.CLE_OF
            WHERE a.SOCIETE = ? AND a.NUMERO_SSCC IN ({Marques(sscc.Count)})
            GROUP BY a.NUMERO_SSCC
            """, ct, valeurs);
        while (await rd.ReadAsync(ct)) dlu[rd.Texte(0).Trim()] = rd.Entier(1);
        return dlu;
    }

    // Ligne AB0020 de l'article sur l'OF pour la commande de la ligne d'OPR (cohérence commande / OF) ; 0 si aucune
    public async Task<int> LigneFabricationAsync(OdbcConnection cnx, OdbcTransaction? tx, int societe, int numeroOf, string cleOf,
        string article, string indice, int commande, string cleCommande, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, tx, """
            SELECT COALESCE(MAX(LALIG), 0) FROM {b}.AB0020
            WHERE RSOC = ? AND RDOSS = ? AND LADCLE = ? AND LAART = ? AND LAIND = ? AND LADOSC = ? AND LACLDC = ?
            """, ct, societe, numeroOf, cleOf, article, indice, commande, cleCommande);
        return await rd.ReadAsync(ct) ? rd.Entier(0) : 0;
    }

    public async Task<PrepaEcrite> PreparerAsync(OdbcConnection cnx, PrepaAEcrire p, IReadOnlyList<(int NumeroOf, string CleOf)> ofADeclarer,
        CancellationToken ct)
    {
        var profil = ProfilVerrou(p.Operateur);
        var poses = new List<string>();
        try
        {
            foreach (var (numero, cle) in ofADeclarer)
            {
                var cleVerrou = ReglesDeclaration.CleVerrou(p.Societe, numero, cle);
                await VerrousApplicatifs.PoserAsync(cnx, Bib, "DOSSIER", cleVerrou, profil, MessageVerrou, ct);
                poses.Add(cleVerrou);
            }
            return await TransactionAsync(cnx, async tx => await EcrirePrepaAsync(cnx, tx, p, ct), ct);
        }
        finally
        {
            foreach (var cleVerrou in poses)
                await VerrousApplicatifs.LeverAsync(cnx, Bib, "DOSSIER", cleVerrou, profil, Journal);
        }
    }

    private async Task<PrepaEcrite> EcrirePrepaAsync(OdbcConnection cnx, OdbcTransaction tx, PrepaAEcrire p, CancellationToken ct)
    {
        var unites = await UnitesMouvementAsync(cnx, tx, p.Societe, p.Sscc, false, ct);
        ExigerToutes(unites, p.Sscc);
        foreach (var u in unites)
            if (u.Statut is not ("0" or "1" or "2"))
                throw new RefusAtelierException($"L'unité {u.Sscc} est déjà en préparation ou conditionnée ou expédiée.", u.Sscc);
        var total = unites.Sum(u => u.Quantite);
        if (await Executer(cnx, tx, "UPDATE {b}.OPR015 SET ODQPREP = ODQPREP + ? WHERE RSOC = ? AND ODNUM = ? AND ODNLIG = ?",
                ct, total, p.Societe, p.Opr, p.NumeroLigne) != 1)
            throw new RefusAtelierException("La ligne d'OPR n'existe plus : relisez l'OPR.");

        var maintenant = DateTime.Now;
        var stocks = new List<(string, int, string, string)>();

        // Unités fabriquées : vers l'emplacement de préparation, au dépôt principal
        foreach (var u in unites.Where(u => u.Statut != "0"))
        {
            await InsererA900Async(cnx, tx, p.Societe, maintenant, p.TypeStock, p.Depot, u.Lot, u.Emplacement, p.Emplacement, u.Article,
                u.Indice, u.Quantite, u.Sscc, ct);
            if (u.Depot != p.Depot)
            {
                var (famille, sousFamille) = await FamilleAsync(cnx, tx, p.Societe, u.Article, u.Indice, ct);
                await InsererTransfertA700Async(cnx, tx, p.Societe, maintenant, p.TypeStock, p.CodeMouvement, u.Depot, p.Depot, u.Article,
                    u.Indice, famille, sousFamille, u.Quantite, u.Emplacement, u.Lot, u.Sscc, ct);
                stocks.Add((p.TypeStock, u.Depot, u.Article, u.Indice));
            }
            stocks.Add((p.TypeStock, p.Depot, u.Article, u.Indice));
            await Executer(cnx, tx, """
                UPDATE {b}.PROD_ENTITE SET STATUT = '3', OPERATEUR_SORTIE_STOCK = ?, EMPLACEMENT = ?, DEPOT = ?, NUMERO_OPR = ?,
                    NUMERO_LIGNE_OPR = ?
                WHERE SOCIETE = ? AND NUMERO_SSCC = ?
                """, ct, p.Operateur, p.Emplacement, p.Depot, p.Opr, p.NumeroLigne, p.Societe, u.Sscc);
        }

        // Unités à fabriquer : déclarées (écriture du socle) sur la ligne AB0020 de la commande, puis en préparation
        var aDeclarer = unites.Where(u => u.Statut == "0").GroupBy(u => (u.NumeroOf, CleOf: u.CleOf.Trim(), u.Article, u.Indice)).ToList();
        foreach (var g in aDeclarer)
        {
            var ligne = await LigneFabricationAsync(cnx, tx, p.Societe, g.Key.NumeroOf, g.Key.CleOf, g.Key.Article, g.Key.Indice,
                p.Ligne.Commande, p.Ligne.CleCommande, ct);
            if (ligne == 0) throw new RefusAtelierException(ReglesPrepa.Incoherence, g.First().Sscc);
            List<string> sscc = [.. g.Select(u => u.Sscc)];
            await EcrireDeclarationAsync(cnx, tx, new DeclarationAEcrire(p.Societe, p.Operateur, g.Key.NumeroOf, g.Key.CleOf, g.Key.Article,
                g.Key.Indice, sscc, ASolder: false, p.Depot, p.Emplacement, p.TypeStock, Ligne: ligne), ct);
            object?[] valeurs = [p.Operateur, p.Operateur, p.Opr, p.NumeroLigne, p.Societe, .. sscc];
            await Executer(cnx, tx, $"""
                UPDATE {"{b}"}.PROD_ENTITE SET STATUT = '3', OPERATEUR_SORTIE_STOCK = ?, OPERATEUR_MISE_EN_STOCK = ?, NUMERO_OPR = ?,
                    NUMERO_LIGNE_OPR = ?
                WHERE SOCIETE = ? AND NUMERO_SSCC IN ({Marques(sscc.Count)})
                """, ct, valeurs);
            stocks.Add((p.TypeStock, p.Depot, g.Key.Article, g.Key.Indice));
        }
        return new PrepaEcrite(new MouvementEcrit(unites.Count, total, [], [.. stocks.Distinct()]), aDeclarer.Sum(g => g.Count()));
    }
}

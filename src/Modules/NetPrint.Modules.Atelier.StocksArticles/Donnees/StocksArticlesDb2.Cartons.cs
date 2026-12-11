using System.Data.Odbc;
using Microsoft.Extensions.Logging;
using NetPrint.Socle.Donnees;
using NetPrint.Modules.Atelier.StocksArticles.Partage;
using NetPrint.Modules.Atelier.StocksArticles.Services;

namespace NetPrint.Modules.Atelier.StocksArticles.Donnees;

// =====================================================================
// Conditionnement de StocksArticles (lot SA5) : lectures des cartons d'un OPR (colis de getOpr d'ArticlesController) et
// écritures (ajouteCarton, ajouteUnitesDansCarton, retireUnitesCarton, supprimeCarton, clotureCarton, ouvreCarton), chacune en
// UNE transaction, le carton relu et verrouillé (état refait : ni sur un BL, ouvert si son contenu change). Tables journalisées :
// PROD_COLISAGE (db/db2/20261209-1500), PROD_ENTITE.
// =====================================================================
internal sealed partial class StocksArticlesDb2
{
    // Statut de l'OPR (OPR010.OESTAT : 4 = livré) ; null si l'OPR n'existe pas
    public async Task<string?> StatutOprAsync(OdbcConnection cnx, int societe, int opr, CancellationToken ct)
    {
        await using var rd = await Lire(cnx, "SELECT OESTAT FROM {b}.OPR010 WHERE RSOC = ? AND OENUM = ?", ct, societe, opr);
        return await rd.ReadAsync(ct) ? rd.Texte(0).Trim() : null;
    }

    // Cartons de l'OPR (PROD_COLISAGE) et leurs unités, par carton, article, OF et SSCC ; type de carton (matière, C000F),
    // palette, hauteur ; par unité, référence propre au client de l'OF (SPF022) et unité de vente (lot PET2, PETgetOpr)
    public async Task<List<CartonStocks>> CartonsAsync(OdbcConnection cnx, int societe, int opr, CancellationToken ct)
    {
        var cartons = new List<(CartonStocks Carton, List<UniteCarton> Unites)>();
        await using var rd = await Lire(cnx, """
            SELECT a.NUMERO_COLISAGE, a.CLOTURE, COALESCE(a.POIDS, 0), COALESCE(a.NUMERO_BL, 0), b.NUMERO_SSCC,
                   COALESCE(b.ARTICLE, ''), COALESCE(b.INDICE, ''), COALESCE(art.ADES, ''), COALESCE(art.ARFIMP, ''),
                   COALESCE(b.DEPOT, 0), COALESCE(b.EMPLACEMENT, ''), COALESCE(b.QUANTITE_EX, 0), COALESCE(b.NUMERO_OF, 0),
                   COALESCE(b.CLE_OF, ''), COALESCE(cde.RDOSS, 0), COALESCE(cde.CCDCLE, ''), COALESCE(cde.CCREFC, ''),
                   COALESCE(d.CMODIR, ''),
                   COALESCE(a.MATIERE_CARTON, 0), COALESCE(m.GNOM, ''), COALESCE(m.GTYPEMB, ''), COALESCE(a.HAUTEUR_PALETTE, 0),
                   COALESCE(art.AUNITE, ''),
                   COALESCE((SELECT MAX(j.ARREF) FROM {b}.SPF022 j WHERE j.RSOC = art.RSOC AND j.AARTIC = art.AARTIC
                                 AND j.AINDIC = art.AINDIC AND j.ARGEN = c.RGEN AND j.ARCLI = c.RCLI), '')
            FROM {b}.PROD_COLISAGE a
            LEFT JOIN {b}.C000F m ON m.RSOC = a.SOCIETE AND m.RMATIE = a.MATIERE_CARTON
            LEFT JOIN {b}.PROD_ENTITE b ON a.SOCIETE = b.SOCIETE AND a.NUMERO_COLISAGE = b.NUMERO_COLISAGE AND a.NUMERO_OPR = b.NUMERO_OPR
            LEFT JOIN {b}.SPF010 art ON b.SOCIETE = art.RSOC AND b.ARTICLE = art.AARTIC AND b.INDICE = art.AINDIC
            LEFT JOIN {b}.AB001 c ON b.SOCIETE = c.RSOC AND b.NUMERO_OF = c.RDOSS AND b.CLE_OF = c.CCDCLE
            LEFT JOIN {b}.AA0003 d ON c.RSOC = d.RSOC AND c.RGEN = d.RGEN AND c.RCLI = d.RCLI
            LEFT JOIN {b}.OPR015 opr ON b.SOCIETE = opr.RSOC AND b.NUMERO_OPR = opr.ODNUM AND b.NUMERO_LIGNE_OPR = opr.ODNLIG
            LEFT JOIN {b}.AB001 cde ON opr.RSOC = cde.RSOC AND opr.ODNCDE = cde.RDOSS AND opr.ODNCLE = cde.CCDCLE
            WHERE a.SOCIETE = ? AND a.NUMERO_OPR = ?
            ORDER BY a.NUMERO_COLISAGE, b.ARTICLE, b.NUMERO_OF, b.NUMERO_SSCC
            """, ct, societe, opr);
        while (await rd.ReadAsync(ct))
        {
            var numero = rd.Entier(0);
            if (cartons.Count == 0 || cartons[^1].Carton.Numero != numero)
            {
                List<UniteCarton> liste = [];
                var matiere = rd.Entier(18);
                cartons.Add((new CartonStocks(numero, rd.Nombre(2), rd.Texte(1).Trim() == "O", rd.Entier(3), liste)
                {
                    Matiere = matiere,
                    TypeCarton = ReglesConditionnement.DesignationType(matiere, rd.Texte(19)),
                    Palette = ReglesConditionnement.EstPalette(rd.Texte(20)),
                    HauteurPalette = rd.Nombre(21),
                }, liste));
            }
            var sscc = rd.Texte(4).Trim();
            if (sscc == "") continue;
            cartons[^1].Unites.Add(new UniteCarton(sscc, rd.Texte(5).Trim(), rd.Texte(6).Trim(), rd.Texte(7).Trim(), rd.Texte(8).Trim(),
                rd.Entier(9), rd.Texte(10).Trim(), rd.Nombre(11), rd.Entier(12), rd.Texte(13).Trim(), rd.Entier(14), rd.Texte(15).Trim(),
                rd.Texte(16).Trim(), rd.Texte(17).Trim())
            {
                UniteVente = rd.Texte(22).Trim(),
                RefClient = rd.Texte(23).Trim(),
            });
        }
        return [.. cartons.Select(c => c.Carton)];
    }

    // Types de carton de la société (PETgetMatieresCarton) : matières de statut 3 « CAR » ; palette si C000F.GTYPEMB = 2
    public async Task<List<TypeCarton>> TypesCartonAsync(OdbcConnection cnx, int societe, CancellationToken ct)
    {
        var types = new List<TypeCarton>();
        await using var rd = await Lire(cnx, """
            SELECT RMATIE, COALESCE(GNOM, ''), COALESCE(GTYPEMB, '') FROM {b}.C000F WHERE RSOC = ? AND GSTAT3 = 'CAR'
            ORDER BY GNOM, RMATIE
            """, ct, societe);
        while (await rd.ReadAsync(ct))
            types.Add(new TypeCarton(rd.Entier(0), rd.Texte(1).Trim(), ReglesConditionnement.EstPalette(rd.Texte(2))));
        return types;
    }

    // Poids du carton (calculePoidsCarton) : quantité, poids unitaire et conditionnement de l'article (SPF010.APDSU, AEMBP) de
    // chaque unité, et poids à vide du type de carton (C000F.GPDSUN)
    public async Task<(List<(decimal Quantite, decimal PoidsUnitaire, decimal Conditionnement)> Unites, decimal PoidsVide)> PoidsCartonAsync(
        OdbcConnection cnx, int societe, int opr, int carton, CancellationToken ct)
    {
        var unites = new List<(decimal, decimal, decimal)>();
        await using (var rd = await Lire(cnx, """
                         SELECT COALESCE(b.QUANTITE_EX, 0), COALESCE(art.APDSU, 0), COALESCE(art.AEMBP, 0)
                         FROM {b}.PROD_ENTITE b
                         LEFT JOIN {b}.SPF010 art ON b.SOCIETE = art.RSOC AND b.ARTICLE = art.AARTIC AND b.INDICE = art.AINDIC
                         WHERE b.SOCIETE = ? AND b.NUMERO_OPR = ? AND b.NUMERO_COLISAGE = ?
                         """, ct, societe, opr, carton))
            while (await rd.ReadAsync(ct)) unites.Add((rd.Nombre(0), rd.Nombre(1), rd.Nombre(2)));
        var vide = 0m;
        await using (var rd = await Lire(cnx, """
                         SELECT COALESCE(m.GPDSUN, 0) FROM {b}.PROD_COLISAGE a
                         LEFT JOIN {b}.C000F m ON m.RSOC = a.SOCIETE AND m.RMATIE = a.MATIERE_CARTON
                         WHERE a.SOCIETE = ? AND a.NUMERO_OPR = ? AND a.NUMERO_COLISAGE = ?
                         """, ct, societe, opr, carton))
            if (await rd.ReadAsync(ct)) vide = rd.Nombre(0);
        return (unites, vide);
    }

    // Nouveau carton : n° = dernier carton de l'OPR + 1 (l'OPR est verrouillé le temps de le lire). Comme les PHP (StocksArticles,
    // PET, Nortier), le n° est écrit dans la colonne CARTON ; NUMERO_COLISAGE est alimentée par la base (plan SA5, point 1).
    // Type de carton (StocksArticles PETREL, PETajouteCarton) : MATIERE_CARTON, écrite seulement s'il est donné.
    public async Task<int> NouveauCartonAsync(OdbcConnection cnx, int societe, int opr, string operateur, int? matiere, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            await using (var rd = await Lire(cnx, tx, """
                             SELECT OESTAT FROM {b}.OPR010 WHERE RSOC = ? AND OENUM = ? WITH RS USE AND KEEP EXCLUSIVE LOCKS
                             """, ct, societe, opr))
                if (!await rd.ReadAsync(ct)) throw new RefusAtelierException("OPR non trouvé.");
            var numero = 0;
            await using (var rd = await Lire(cnx, tx, """
                             SELECT COALESCE(MAX(NUMERO_COLISAGE), 0) FROM {b}.PROD_COLISAGE WHERE SOCIETE = ? AND NUMERO_OPR = ?
                             """, ct, societe, opr))
                if (await rd.ReadAsync(ct)) numero = rd.Entier(0);
            numero++;
            if (matiere is { } type)
                await Executer(cnx, tx, """
                    INSERT INTO {b}.PROD_COLISAGE (SOCIETE, CARTON, NUMERO_OPR, CLOTURE, OPERATEUR_COLISAGE, MATIERE_CARTON)
                    VALUES (?, ?, ?, 'N', ?, ?)
                    """, ct, societe, numero, opr, operateur, type);
            else
                await Executer(cnx, tx, """
                    INSERT INTO {b}.PROD_COLISAGE (SOCIETE, CARTON, NUMERO_OPR, CLOTURE, OPERATEUR_COLISAGE) VALUES (?, ?, ?, 'N', ?)
                    """, ct, societe, numero, opr, operateur);
            return numero;
        }, ct);

    // Unités mises dans le carton (statut 4) : relues et verrouillées, contrôle COL refait
    public async Task<int> AjouterUnitesAsync(OdbcConnection cnx, int societe, int opr, int carton, IReadOnlyList<string> sscc,
        CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            await CartonVerrouilleAsync(cnx, tx, societe, opr, carton, ouvertExige: true, ct);
            var unites = await UnitesMouvementAsync(cnx, tx, societe, sscc, false, ct);
            ExigerToutes(unites, sscc);
            foreach (var u in unites)
                if (ReglesConditionnement.Refus(u.Sscc, u.Statut, u.NumeroOpr, opr) is { } refus) throw new RefusAtelierException(refus, u.Sscc);
            object?[] valeurs = [carton, societe, opr, .. sscc];
            return await Executer(cnx, tx, $"""
                UPDATE {"{b}"}.PROD_ENTITE SET STATUT = '4', NUMERO_COLISAGE = ?
                WHERE SOCIETE = ? AND NUMERO_OPR = ? AND STATUT = '3' AND NUMERO_SSCC IN ({Marques(sscc.Count)})
                """, ct, valeurs);
        }, ct);

    // Unités retirées du carton (statut 3, carton 0) : toutes doivent y être encore
    public async Task<int> RetirerUnitesAsync(OdbcConnection cnx, int societe, int opr, int carton, IReadOnlyList<string> sscc,
        CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            await CartonVerrouilleAsync(cnx, tx, societe, opr, carton, ouvertExige: true, ct);
            object?[] valeurs = [societe, opr, carton, .. sscc];
            var faites = await Executer(cnx, tx, $"""
                UPDATE {"{b}"}.PROD_ENTITE SET STATUT = '3', NUMERO_COLISAGE = 0
                WHERE SOCIETE = ? AND NUMERO_OPR = ? AND NUMERO_COLISAGE = ? AND STATUT = '4' AND NUMERO_SSCC IN ({Marques(sscc.Count)})
                """, ct, valeurs);
            if (faites != sscc.Count) throw new RefusAtelierException("Une unité n'est plus dans le carton : relisez le carton.");
            return faites;
        }, ct);

    // Suppression : unités du carton au statut 3 (carton 0), puis le carton
    public async Task<int> SupprimerCartonAsync(OdbcConnection cnx, int societe, int opr, int carton, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            await CartonVerrouilleAsync(cnx, tx, societe, opr, carton, ouvertExige: false, ct);
            var unites = await Executer(cnx, tx, """
                UPDATE {b}.PROD_ENTITE SET STATUT = '3', NUMERO_COLISAGE = 0
                WHERE SOCIETE = ? AND NUMERO_OPR = ? AND NUMERO_COLISAGE = ? AND STATUT IN ('3', '4')
                """, ct, societe, opr, carton);
            await Executer(cnx, tx, "DELETE FROM {b}.PROD_COLISAGE WHERE SOCIETE = ? AND NUMERO_OPR = ? AND NUMERO_COLISAGE = ?",
                ct, societe, opr, carton);
            return unites;
        }, ct);

    // Clôture (poids) ou réouverture (poids 0) ; hauteur de la palette (StocksArticles PETREL, clotureCarton) écrite seulement si
    // elle est donnée (0 à la réouverture)
    public async Task FermerCartonAsync(OdbcConnection cnx, int societe, int opr, int carton, bool cloture, decimal poids,
        decimal? hauteurPalette, CancellationToken ct) =>
        await TransactionAsync(cnx, async tx =>
        {
            await CartonVerrouilleAsync(cnx, tx, societe, opr, carton, ouvertExige: cloture, ct);
            return hauteurPalette is { } hauteur
                ? await Executer(cnx, tx, """
                    UPDATE {b}.PROD_COLISAGE SET CLOTURE = ?, POIDS = ?, HAUTEUR_PALETTE = ?
                    WHERE SOCIETE = ? AND NUMERO_OPR = ? AND NUMERO_COLISAGE = ?
                    """, ct, cloture ? "O" : "N", cloture ? poids : 0m, cloture ? hauteur : 0m, societe, opr, carton)
                : await Executer(cnx, tx, """
                    UPDATE {b}.PROD_COLISAGE SET CLOTURE = ?, POIDS = ? WHERE SOCIETE = ? AND NUMERO_OPR = ? AND NUMERO_COLISAGE = ?
                    """, ct, cloture ? "O" : "N", cloture ? poids : 0m, societe, opr, carton);
        }, ct);

    // Carton relu et verrouillé dans la transaction, état refait (ReglesConditionnement.RefusCarton)
    private async Task CartonVerrouilleAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, int opr, int carton, bool ouvertExige,
        CancellationToken ct)
    {
        CartonStocks? lu = null;
        await using (var rd = await Lire(cnx, tx, """
                         SELECT CLOTURE, COALESCE(NUMERO_BL, 0) FROM {b}.PROD_COLISAGE
                         WHERE SOCIETE = ? AND NUMERO_OPR = ? AND NUMERO_COLISAGE = ?
                         WITH RS USE AND KEEP EXCLUSIVE LOCKS
                         """, ct, societe, opr, carton))
            if (await rd.ReadAsync(ct)) lu = new CartonStocks(carton, 0, rd.Texte(0).Trim() == "O", rd.Entier(1), []);
        if (ReglesConditionnement.RefusCarton(lu, ouvertExige) is { } refus) throw new RefusAtelierException(refus);
    }

    // Fichier déposé sur l'IFS (étiquettes des cartons) par la connexion DB2 : QSYS2.IFS_WRITE_BINARY, remplacé s'il existe ;
    // false si l'écriture échoue (journalisé : dossier absent, droits, IBM i sans IFS_WRITE_BINARY)
    public async Task<bool> EcrireIfsAsync(OdbcConnection cnx, string chemin, byte[] contenu, CancellationToken ct)
    {
        try
        {
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = "CALL QSYS2.IFS_WRITE_BINARY(PATH_NAME => ?, LINE => ?, OVERWRITE => 'REPLACE', END_OF_LINE => 'NONE')";
            cmd.Parameters.Valeur(chemin);
            cmd.Parameters.Binaire(contenu);
            await cmd.ExecuteNonQueryAsync(ct);
            return true;
        }
        catch (OdbcException ex)
        {
            Journal.LogWarning(ex, "Atelier : étiquette non déposée sur l'IFS ({Chemin})", chemin);
            return false;
        }
    }
}

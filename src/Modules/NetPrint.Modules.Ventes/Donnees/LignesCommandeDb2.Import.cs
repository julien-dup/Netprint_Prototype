using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Modules.Ventes.Services.Import;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;
using M = NetPrint.Modules.Ventes.Services.Import.MoteurImportCommande;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Import de lignes depuis un fichier Excel : lectures groupées pour l'analyse, puis écriture de toutes les lignes en une
// transaction (NEG100, NEG100T, NEG100E, NEG100S), avec les mêmes colonnes que la saisie d'une ligne (MAJ520) et le
// recalcul des lignes « à la demande » et de l'en-tête. Remplace le transit NEGIMP / NEGIMPS du WinDev.
// =====================================================================
internal sealed partial class LignesCommandeDb2
{
    private const int TailleLot = 200;

    // Articles des valeurs de la colonne article : par référence imprimée (articles non clôturés, R4) ou par code (indice vide)
    public async Task<Dictionary<string, IReadOnlyList<M.ArticleImport>>> ArticlesImportAsync(int societe, IReadOnlyList<string> valeurs,
        bool referenceImprimee, CancellationToken ct)
    {
        var b = Bib;
        var resultat = new Dictionary<string, List<M.ArticleImport>>(StringComparer.Ordinal);
        await using var cnx = await OuvrirAsync(ct);
        // AARTIC et ARFIMP font 15 caractères : une valeur plus longue ne peut pas exister (et serait refusée par le pilote)
        foreach (var lot in valeurs.Where(v => v.Length <= 15).Chunk(TailleLot))
        {
            var marqueurs = string.Join(", ", lot.Select(_ => "?"));
            var filtre = referenceImprimee ? $"a.ARFIMP IN ({marqueurs}) AND a.AREMPL <> 'C'" : $"a.AARTIC IN ({marqueurs}) AND a.AINDIC = ' '";
            await using var rd = await Lire(cnx, $"""
                SELECT TRIM(a.AARTIC), TRIM(a.AINDIC), TRIM(a.ARFIMP), a.APVENT, {ColonnesArticle(b)}
                FROM {b}.SPF010 a WHERE a.RSOC = ? AND {filtre}
                ORDER BY a.AARTIC, a.AINDIC
                """, ct, [societe, .. lot]);
            while (await rd.ReadAsync(ct))
            {
                var article = new M.ArticleImport(rd.Texte(0), rd.Texte(1), rd.Texte(2), rd.Nombre(3), LireArticle(rd, 4));
                var cle = referenceImprimee ? article.ReferenceImprimee : article.Code;
                if (!resultat.TryGetValue(cle, out var liste)) resultat[cle] = liste = [];
                liste.Add(article);
            }
        }
        return resultat.ToDictionary(x => x.Key, x => (IReadOnlyList<M.ArticleImport>)x.Value, StringComparer.Ordinal);
    }

    // Diviseurs des unités de vente existantes (AA00083 « UV »)
    public async Task<Dictionary<string, long>> TnumsAsync(int societe, IReadOnlyList<string> unites, CancellationToken ct)
    {
        var tnums = new Dictionary<string, long>(StringComparer.Ordinal);
        if (unites.Count == 0) return tnums;
        await using var cnx = await OuvrirAsync(ct);
        foreach (var lot in unites.Chunk(TailleLot))
        {
            await using var rd = await Lire(cnx, $"""
                SELECT TRIM(RARG), TNUM FROM {Bib}.AA00083 WHERE RSOC = ? AND RTABLE = 'UV' AND TTAG <> '*' AND RARG IN ({string.Join(", ", lot.Select(_ => "?"))})
                """, ct, [societe, .. lot]);
            while (await rd.ReadAsync(ct)) tnums[rd.Texte(0)] = Convert.ToInt64(rd.GetValue(1));
        }
        return tnums;
    }

    // Tout ce que l'analyse lit de la commande : adresses du client, client EDI, nombre et dernier n° de lignes, lignes
    // « à la demande » non soldées (mode E)
    public async Task<(HashSet<int> Adresses, bool ClientEdi, int Lignes, int Derniere, List<int> ALaDemande)> EtatImportAsync(
        int societe, CleCommande cle, ContexteLigne c, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        var adresses = new HashSet<int>();
        await using (var rd = await Lire(cnx, $"SELECT ALNLIG FROM {b}.A500F WHERE RSOC = ? AND RGEN = ? AND RCLI = ?", ct,
                         societe, c.CompteGeneral, c.CompteClient))
            while (await rd.ReadAsync(ct)) adresses.Add(rd.Entier(0));
        var edi = false;
        await using (var rd = await Lire(cnx, $"SELECT 1 FROM {b}.PRT057F WHERE RSOC = ? AND RGEN = ? AND RCLI = ? AND PFFMT LIKE 'EDI%' FETCH FIRST 1 ROW ONLY",
                         ct, societe, c.CompteGeneral, c.CompteClient))
            edi = await rd.ReadAsync(ct);
        int lignes = 0, derniere = 0;
        await using (var rd = await Lire(cnx, $"SELECT COUNT(*), COALESCE(MAX(DNNLIG), 0) FROM {b}.NEG100 WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ?",
                         ct, societe, cle.Numero, cle.Cle))
            if (await rd.ReadAsync(ct)) (lignes, derniere) = (rd.Entier(0), rd.Entier(1));
        var aLaDemande = new List<int>();
        await using (var rd = await Lire(cnx, $"""
                         SELECT DNNLIG FROM {b}.NEG100 WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ? AND DNSTAT = '3' AND DNSOLD <> 'O'
                         ORDER BY DNNLIG
                         """, ct, societe, cle.Numero, cle.Cle))
            while (await rd.ReadAsync(ct)) aLaDemande.Add(rd.Entier(0));
        return (adresses, edi, lignes, derniere, aLaDemande);
    }

    // ------------------------------------------------------------------
    // Écriture de l'import, tout ou rien. Les n° de lignes suivent la dernière ligne de la commande au moment de l'écriture.
    // Renvoie le premier et le dernier n° créés.
    // ------------------------------------------------------------------
    public async Task<(int Premiere, int Derniere)> ImporterAsync(int societe, string profil, CleCommande cle, ContexteLigne c,
        IReadOnlyList<M.LigneGeneree> lignes, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var validee = false;
        try
        {
            await Executer(cnx, tx, $"UPDATE {b}.AB001 SET CCDES1 = CCDES1 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?", ct,
                societe, cle.Numero, cle.Cle);
            int derniere;
            await using (var rd = await Lire(cnx, tx, $"SELECT COALESCE(MAX(DNNLIG), 0) FROM {b}.NEG100 WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ?",
                             ct, societe, cle.Numero, cle.Cle))
            {
                await rd.ReadAsync(ct);
                derniere = rd.Entier(0);
            }
            if (derniere + lignes.Count > 999)
                throw new RegleMetierException($"L'import créerait {lignes.Count} lignes : la commande dépasserait 999 lignes.");

            // Lignes « à la demande » existantes (mode E) : toujours « à la demande », non soldées, du même article
            foreach (var origine in lignes.Where(g => g.RangOrigine is null && g.Ligne.LigneOrigine > 0).Select(g => g.Ligne).DistinctBy(l => l.LigneOrigine))
            {
                var o = await LigneDansTransactionAsync(cnx, tx, b, societe, cle, origine.LigneOrigine, ct, verrou: true);
                if (o is null || o.Statut != StatutsLigne.ALaDemande || o.Soldee || o.Article != origine.Article || o.Indice != origine.Indice)
                    throw new RegleMetierException($"La ligne {origine.LigneOrigine} n'est plus une ligne « à la demande » en cours de l'article {origine.Article} : relancez l'analyse.");
            }

            var numeros = new Dictionary<int, int>();   // rang → n° de ligne
            var origines = new SortedSet<int>();
            var colonnesTexte = string.Join(", ", Enumerable.Range(1, 19).Select(i => i < 10 ? $"DNTXT{i}" : $"DNTX{i}"));
            foreach (var g in lignes.OrderBy(x => x.Rang))
            {
                var l = g.Ligne.Copier();
                l.NumeroLigne = derniere + numeros.Count + 1;
                numeros[g.Rang] = l.NumeroLigne;
                if (g.RangOrigine is { } ro) l.LigneOrigine = numeros[ro];
                if (g.RangCompose is { } rc) l.LigneComposee = numeros[rc];   // composant d'un article composé (DNLCOM)
                if (l.EstAppel) origines.Add(l.LigneOrigine);

                var colonnes = ColonnesLigne(c, l, g.Tnum, null);
                await Executer(cnx, tx,
                    $"INSERT INTO {b}.NEG100 (RSOC, RDOSS, DNDCLE, DNNLIG, {string.Join(", ", colonnes.Select(x => x.Colonne))}) " +
                    $"VALUES (?, ?, ?, ?, {string.Join(", ", colonnes.Select(_ => "?"))})", ct,
                    [societe, cle.Numero, cle.Cle, l.NumeroLigne, .. colonnes.Select(x => x.Valeur)]);
                var texte = TexteEnLignes(l.Texte);
                if (texte.Any(t => t != ""))
                    await Executer(cnx, tx, $"INSERT INTO {b}.NEG100T (RSOC, RDOSS, DNDCLE, DNNLIG, {colonnesTexte}) VALUES (?, ?, ?, ?, {string.Join(", ", texte.Select(_ => "?"))})",
                        ct, [societe, cle.Numero, cle.Cle, l.NumeroLigne, .. texte]);
                await JournalAsync(cnx, tx, b, societe, cle, l.NumeroLigne, "C", null, l, MoteurPrixCommande.PrixNet(l.PrixBrut ?? 0, l.Remise ?? 0),
                    c, profil, ct);

                var n = 0;
                foreach (var s in g.SousReferences)
                    await Executer(cnx, tx, $"""
                        INSERT INTO {b}.NEG100S (RSOC, RDOSS, DNDCLE, DNNLIG, DSNLIG, DSNPOS, DSSREF, DSMARQ, DSQTEC, DSDES, DSDESS, DSCDEC,
                            DSCEMC, DSNBPO, DSCCLI, DSDOSH, DSPROC)
                        VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
                        """, ct, societe, cle.Numero, cle.Cle, l.NumeroLigne, ++n, s.NumeroPose, s.Code, s.Marque, s.Quantite,
                        s.DesignationDossier, s.Designation, s.RefCommande, s.CodeEmballage, s.NombrePoses, s.CodeClient, s.RefDossier,
                        s.RefProduit);
            }

            // Date de dernière commande des articles
            if (c.DateDossier is { } dd)
                foreach (var (article, indice) in lignes.Select(g => (g.Ligne.Article, g.Ligne.Indice)).Distinct())
                    await Executer(cnx, tx, $"UPDATE {b}.SPF010 SET ADTCDE = ? WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ? AND ADTCDE < ?", ct,
                        BaseDb2.AAAAMMJJ(dd), societe, article, indice, BaseDb2.AAAAMMJJ(dd));

            // Lignes « à la demande » : quantité appelée, reste, solde (moteur des appels)
            foreach (var origine in origines) await RecalculerOrigineAsync(cnx, tx, b, societe, profil, cle, c, origine, ct);
            await RecalculerEnTeteAsync(cnx, tx, b, societe, profil, cle, c, ct);
            await tx.CommitAsync(ct);
            validee = true;
            return (derniere + 1, derniere + lignes.Count);
        }
        finally
        {
            if (!validee) await tx.RollbackAsync(CancellationToken.None);
        }
    }
}

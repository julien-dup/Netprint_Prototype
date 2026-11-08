using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using System.Text;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Saisie des proformas (Fen_SaisieProforma, suppression de FEN_Proforma) : valeurs par défaut du tiers (R5 : AA0003 et adresse
// A500F de facturation CDNAF, ou AX00F ; pied CLITXF, R12), article (désignation et texte SPF021 dans la langue du tiers, sinon
// SPF010, R6), listes (AA00081 'RG', FAC020 'V', AA00083 'UV'), contrôles d'existence, et écritures PRO200 / PRO200D / PRO200T /
// PRO201 en une transaction (le WinDev enchaînait les requêtes sans transaction et ignorait les erreurs, A7). N° : compteur
// AA00082 'FP' incrémenté dans la transaction (R2, atomique : A8 corrigé). Modification : en-tête verrouillé, puis empreinte de
// la proforma comparée à celle lue à l'ouverture.
// =====================================================================
internal sealed partial class ProformasDb2
{
    public enum ResultatEcriture { Fait, PasseeEnCommande, Modifiee }

    public sealed record ArticleProforma(string Designation, string Texte, string Unite, decimal PrixVente, bool Cloture);

    private static readonly string[] ColonnesEntete =
    [
        "RGEN", "RCLI", "RPROSP", "CCDATA", "CCDATM", "CCDATJ", "CCREFC", "CCDENA", "CCDENM", "CCDENJ", "CCMOD", "CCECH", "CCLE", "HTRAN",
        "HTYPP", "FDFJ", "FDNOM", "FDRUE1", "FDRUE2", "FDRUE3", "FDRUE4", "FDPOST", "FDVILL", "FDPAYS", "HOBSIN", "PRMENTIONR",
    ];

    // Nouvelle saisie pour un tiers, avec ses valeurs par défaut ; null si le tiers n'existe pas ou est supprimé
    public async Task<SaisieProforma?> PreparerAsync(int societe, CleTiers tiers, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        var adresses = new List<AdresseProforma>();
        string nom, langue, mode, code = "", pied = "";
        int delai, jour, transporteur;
        AdresseProforma adresse;
        if (tiers.EstProspect)
        {
            await using var cmd = Commande(cnx, $"""
                SELECT DRS, DFJ, DRUE1, DRUE2, DPOSTA, DVILLE, DPAYS, DMODE, DNBJOU, DJOULE, DTRANS, DLANG FROM {b}.AX00F
                WHERE RSOC = ? AND RPROSP = ? AND DTAG <> '*'
                """, [societe, tiers.Prospect]);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            if (!await rd.ReadAsync(ct)) return null;
            nom = rd.Texte(0);
            adresse = new AdresseProforma { RaisonSociale = rd.Texte(0), FormeJuridique = rd.Texte(1), Rue1 = rd.Texte(2), Rue2 = rd.Texte(3),
                CodePostal = rd.Texte(4), Ville = rd.Texte(5), Pays = rd.Texte(6) };
            (mode, delai, jour, transporteur, langue) = (rd.Texte(7), rd.Entier(8), rd.Entier(9), rd.Entier(10), rd.Texte(11));
        }
        else
        {
            int adresseFacturation;
            await using (var cmd = Commande(cnx, $"""
                SELECT CNOM, CFJ, CRUE1, CRUE2, CPOSTA, CVILLE, CPAYS, CMODE, CNBJOU, CJOULE, CTRANS, CDOP10, CDCVD, CDNAF FROM {b}.AA0003
                WHERE RSOC = ? AND RGEN = ? AND RCLI = ? AND CTAG <> '*'
                """, [societe, tiers.CompteGeneral, tiers.CompteClient]))
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
            {
                if (!await rd.ReadAsync(ct)) return null;
                nom = rd.Texte(0);
                adresse = new AdresseProforma { Libelle = "Adresse du client", RaisonSociale = rd.Texte(0), FormeJuridique = rd.Texte(1),
                    Rue1 = rd.Texte(2), Rue2 = rd.Texte(3), CodePostal = rd.Texte(4), Ville = rd.Texte(5), Pays = rd.Texte(6) };
                (mode, delai, jour, transporteur, langue, code, adresseFacturation) =
                    (rd.Texte(7), rd.Entier(8), rd.Entier(9), rd.Entier(10), rd.Texte(11), rd.Texte(12), rd.Entier(13));
            }
            adresses.Add(adresse.Copier());
            // Adresses de facturation du client ; celle du client (CDNAF) est proposée (le WinDev prenait la 1ʳᵉ adresse A500F)
            await using (var cmd = Commande(cnx, $"""
                SELECT ALNLIG, ALFJ, ALRS, ALRUE1, ALRUE2, ALRUE3, ALRUE4, ALPOST, ALVILL, ALPAY FROM {b}.A500F
                WHERE RSOC = ? AND RGEN = ? AND RCLI = ? AND ALTAG <> '*' AND (ALFACT = 'O' OR ALNLIG = ?) ORDER BY ALNLIG
                """, [societe, tiers.CompteGeneral, tiers.CompteClient, adresseFacturation]))
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
                while (await rd.ReadAsync(ct))
                {
                    var a = new AdresseProforma
                    {
                        Libelle = $"Adresse {rd.Entier(0)} · {rd.Texte(2)} · {rd.Texte(8)}", FormeJuridique = rd.Texte(1), RaisonSociale = rd.Texte(2),
                        Rue1 = rd.Texte(3), Rue2 = rd.Texte(4), Rue3 = rd.Texte(5), Rue4 = rd.Texte(6), CodePostal = rd.Texte(7), Ville = rd.Texte(8), Pays = rd.Texte(9),
                    };
                    adresses.Add(a);
                    if (adresseFacturation > 0 && rd.Entier(0) == adresseFacturation) adresse = a.Copier();
                }
            await using (var cmd = Commande(cnx, $"SELECT CTTXT FROM {b}.CLITXF WHERE RSOC = ? AND RGEN = ? AND RCLI = ? ORDER BY CTNLIG",
                             [societe, tiers.CompteGeneral, tiers.CompteClient]))
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
            {
                var lignes = new List<string>();
                while (await rd.ReadAsync(ct)) lignes.Add(rd.IsDBNull(0) ? "" : rd.GetString(0).TrimEnd());
                pied = string.Join("\n", ReglesProforma.Lignes(string.Join("\n", lignes)));
            }
        }
        var (modes, codes, unites) = await ListesAsync(cnx, societe, ct);
        return new SaisieProforma
        {
            Tiers = tiers, NomTiers = nom, Langue = langue, Date = DateOnly.FromDateTime(DateTime.Today), ModeReglement = mode, DelaiReglement = delai,
            JourReglement = jour, CodeLigneVente = code, Transporteur = transporteur == 0 ? null : transporteur, Adresse = adresse, Pied = pied,
            ModesReglement = modes, CodesLigneVente = codes, Unites = unites, AdressesFacturation = adresses,
        };
    }

    // Saisie d'une proforma enregistrée (modification), avec son empreinte ; null si elle n'existe pas. Commandee : passée en
    // commande (lecture seule, R3)
    public async Task<(SaisieProforma Saisie, bool Commandee)?> LireSaisieAsync(int societe, int numero, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        // Empreinte lue d'abord : une modification d'un autre poste pendant la lecture fait refuser l'enregistrement
        if (await EmpreinteAsync(cnx, null, societe, numero, ct) is not { } empreinte) return null;
        if (await LireContenuAsync(cnx, societe, numero, ct) is not var (entete, lignes, pied, commandee)) return null;
        var tiers = entete.Tiers;
        var preparee = await PreparerAsync(societe, tiers, ct);
        var (modes, codes, unites) = preparee is null ? await ListesAsync(cnx, societe, ct) : (preparee.ModesReglement, preparee.CodesLigneVente, preparee.Unites);
        var saisie = new SaisieProforma
        {
            Numero = numero, Tiers = tiers, NomTiers = preparee?.NomTiers ?? entete.Adresse.RaisonSociale, Langue = preparee?.Langue ?? "",
            Date = entete.Date, ReferenceCommande = entete.ReferenceCommande, DateCommande = entete.DateCommande, ModeReglement = entete.ModeReglement,
            DelaiReglement = entete.DelaiReglement, JourReglement = entete.JourReglement,
            CodeLigneVente = lignes.Select(l => l.Code).FirstOrDefault(c => c != "") ?? "", Transporteur = entete.Transporteur,
            TypePort = entete.TypePort, ObservationIncoterm = entete.ObservationIncoterm, MentionReglement = entete.MentionReglement,
            Adresse = entete.Adresse, Lignes = [.. lignes.Select(l => l.Ligne)], Pied = pied,
            ModesReglement = modes, CodesLigneVente = codes, Unites = unites, AdressesFacturation = preparee?.AdressesFacturation ?? [],
            Origine = empreinte,
        };
        return (saisie, commandee);
    }

    private sealed record EnteteLu(CleTiers Tiers, DateOnly? Date, string ReferenceCommande, DateOnly? DateCommande, string ModeReglement,
        int DelaiReglement, int JourReglement, int? Transporteur, string TypePort, string ObservationIncoterm, string MentionReglement, AdresseProforma Adresse);

    // En-tête, lignes (avec leur code ligne de vente) et pied d'une proforma, pour une copie ou une modification
    public async Task<(SaisieProforma Modele, bool Commandee)?> LireModeleAsync(int societe, int numero, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        if (await LireContenuAsync(cnx, societe, numero, ct) is not var (entete, lignes, pied, commandee)) return null;
        return (new SaisieProforma { Tiers = entete.Tiers, Lignes = [.. lignes.Select(l => l.Ligne)], Pied = pied,
            CodeLigneVente = lignes.Select(l => l.Code).FirstOrDefault(c => c != "") ?? "" }, commandee);
    }

    // Proforma à passer en commande : tiers, référence et date de commande, règlement, code ligne de vente, lignes
    // CodesLignes : code ligne de vente de chaque ligne (DNCLIG) ; CodeLigneVente : le premier renseigné
    public sealed record ProformaACommander(CleTiers Tiers, string ReferenceCommande, DateOnly? DateCommande, string ModeReglement,
        int DelaiReglement, int JourReglement, string CodeLigneVente, IReadOnlyList<LigneSaisieProforma> Lignes, bool Commandee,
        IReadOnlyList<string> CodesLignes);

    public async Task<ProformaACommander?> LireACommanderAsync(int societe, int numero, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        if (await LireContenuAsync(cnx, societe, numero, ct) is not var (e, lignes, _, commandee)) return null;
        return new(e.Tiers, e.ReferenceCommande, e.DateCommande, e.ModeReglement, e.DelaiReglement, e.JourReglement,
            lignes.Select(l => l.Code).FirstOrDefault(c => c != "") ?? "", [.. lignes.Select(l => l.Ligne)], commandee, [.. lignes.Select(l => l.Code)]);
    }

    // Client d'un prospect passé en client (AX00F.DCPTG / DCPTA, client existant et non supprimé) ; null sinon
    public async Task<CleTiers?> ClientDuProspectAsync(int societe, int prospect, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"SELECT DCPTG, DCPTA FROM {b}.AX00F WHERE RSOC = ? AND RPROSP = ?", [societe, prospect]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct) || rd.Entier(0) == 0 || !int.TryParse(rd.Texte(1), out var auxiliaire) || auxiliaire == 0) return null;
        var cle = CleTiers.Client(rd.Entier(0), auxiliaire);
        await rd.DisposeAsync();
        return await Existe(cnx, null, $"SELECT 1 FROM {b}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ? AND CTAG <> '*'", ct,
            societe, cle.CompteGeneral, cle.CompteClient) ? cle : null;
    }

    // PRCDE : la proforma est réservée (« O ») avant la création de la commande, pour qu'elle ne soit pas passée deux fois, et
    // rendue (« ») si la création échoue ; false si elle n'a pas l'état attendu
    public async Task<bool> MarquerCommandeeAsync(int societe, int numero, bool commandee, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"UPDATE {Bib}.PRO200 SET PRCDE = ? WHERE RSOC = ? AND RPROFO = ? AND PRCDE {(commandee ? "<>" : "=")} 'O'",
            [commandee ? "O" : " ", societe, numero]);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    private async Task<(EnteteLu Entete, List<(string Code, LigneSaisieProforma Ligne)> Lignes, string Pied, bool Commandee)?> LireContenuAsync(
        OdbcConnection cnx, int societe, int numero, CancellationToken ct)
    {
        var b = Bib;
        object?[] cle = [societe, numero];
        EnteteLu entete;
        bool commandee;
        await using (var cmd = Commande(cnx, $"SELECT {string.Join(", ", ColonnesEntete)}, PRCDE FROM {b}.PRO200 WHERE RSOC = ? AND RPROFO = ?", cle))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await rd.ReadAsync(ct)) return null;
            // Client et prospect gardés tous les deux (proforma d'un prospect devenu client) : la modification les réécrit tels quels
            var tiers = new CleTiers(rd.Entier(0), rd.Entier(1), rd.Entier(2));
            entete = new EnteteLu(tiers, BaseDb2.Date(rd.Entier(3), rd.Entier(4), rd.Entier(5)), rd.Texte(6), BaseDb2.Date(rd.Entier(7), rd.Entier(8), rd.Entier(9)),
                rd.Texte(10), rd.Entier(11), rd.Entier(12), rd.Entier(13) == 0 ? null : rd.Entier(13), rd.Texte(14), rd.Texte(24), rd.Texte(25),
                new AdresseProforma { FormeJuridique = rd.Texte(15), RaisonSociale = rd.Texte(16), Rue1 = rd.Texte(17), Rue2 = rd.Texte(18), Rue3 = rd.Texte(19),
                    Rue4 = rd.Texte(20), CodePostal = rd.Texte(21), Ville = rd.Texte(22), Pays = rd.Texte(23) });
            commandee = rd.Texte(26) == "O";
        }
        var textes = new Dictionary<int, string>();
        await using (var cmd = Commande(cnx, $"SELECT DNNLIG, {string.Join(", ", Colonnes19())} FROM {b}.PRO200T WHERE RSOC = ? AND RPROFO = ?", cle))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                textes[rd.Entier(0)] = string.Join("\n", ReglesProforma.Lignes(string.Join("\n", Enumerable.Range(1, 19).Select(i => rd.IsDBNull(i) ? "" : rd.GetString(i).TrimEnd()))));
        var lignes = new List<(string, LigneSaisieProforma)>();
        await using (var cmd = Commande(cnx, $"""
            SELECT DNNLIG, DNCLIG, DNART, DNIND, DNDESA, DNQTEC, DNPUS, DNUV, DNOPT2 FROM {b}.PRO200D WHERE RSOC = ? AND RPROFO = ? ORDER BY DNNLIG
            """, cle))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
            {
                var l = new LigneSaisieProforma
                {
                    Article = rd.Texte(2), Indice = rd.Texte(3), Designation = rd.Texte(4), Quantite = (int)rd.Nombre(5), PrixUnitaire = rd.Nombre(6),
                    Unite = rd.Texte(7), Gratuite = rd.Texte(8) == "O", Texte = textes.GetValueOrDefault(rd.Entier(0)) ?? "", PrixSaisi = true,
                };
                l.ArticleComplete = l.CleArticle;
                lignes.Add((rd.Texte(1), l));
            }
        var pied = new List<string>();
        await using (var cmd = Commande(cnx, $"SELECT FDTXT FROM {b}.PRO201 WHERE RSOC = ? AND RPROFO = ? ORDER BY FDTLIG", cle))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct)) pied.Add(rd.IsDBNull(0) ? "" : rd.GetString(0).TrimEnd());
        return (entete, lignes, string.Join("\n", ReglesProforma.Lignes(string.Join("\n", pied))), commandee);
    }

    private async Task<(IReadOnlyList<(string, string)>, IReadOnlyList<(string, string)>, IReadOnlyList<UniteProforma>)> ListesAsync(
        OdbcConnection cnx, int societe, CancellationToken ct)
    {
        var b = Bib;
        async Task<List<T>> Lire<T>(string sql, Func<DbDataReader, T> ligne)
        {
            await using var cmd = Commande(cnx, sql, [societe]);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            var liste = new List<T>();
            while (await rd.ReadAsync(ct)) liste.Add(ligne(rd));
            return liste;
        }
        var modes = await Lire($"SELECT RARG, TLIB1 FROM {b}.AA00081 WHERE RSOC = ? AND RTABLE = 'RG' AND TTAG <> '*'", rd => (rd.Texte(0), rd.Texte(1)));
        var codes = await Lire($"SELECT RLIGNE, LLIB FROM {b}.FAC020 WHERE RSOC = ? AND LTYPE = 'V'", rd => (rd.Texte(0), rd.Texte(1)));
        var unites = await Lire($"""
            SELECT RARG, MIN(TLIB1), MIN(TNUM) FROM {b}.AA00083 WHERE RSOC = ? AND RTABLE = 'UV' AND TTAG <> '*' AND RARG NOT IN ('.', '..')
            AND LENGTH(RTRIM(RARG)) <= 2 GROUP BY RARG
            """, rd => new UniteProforma(rd.Texte(0), rd.Texte(1), Convert.ToInt64(rd.GetValue(2))));
        // Ordre des codes en C# (tri EBCDIC de DB2 : lettres avant chiffres)
        return ([.. modes.OrderBy(m => m.Item1, StringComparer.Ordinal)], [.. codes.OrderBy(c => c.Item1, StringComparer.Ordinal)],
            [.. unites.Where(u => u.Code != "").OrderBy(u => u.Code, StringComparer.Ordinal)]);
    }

    // R6 : désignation SPF021 dans la langue du tiers (sinon SPF010.ADES) et texte complémentaire SPF021 (sinon SPF010) ;
    // null si l'article n'existe pas
    public async Task<ArticleProforma?> ArticleAsync(int societe, string article, string indice, string langue, CancellationToken ct)
    {
        var b = Bib;
        string[] descriptions = [.. Enumerable.Range(1, 9).Select(i => $"ADESC{i}"), .. Enumerable.Range(10, 10).Select(i => $"ADES{i}")];
        static string Texte(DbDataReader rd, int debut) =>
            string.Join("\n", ReglesProforma.Lignes(string.Join("\n", Enumerable.Range(debut, 19).Select(i => rd.IsDBNull(i) ? "" : rd.GetString(i).TrimEnd()))));
        await using var cnx = await OuvrirAsync(ct);
        ArticleProforma a;
        await using (var cmd = Commande(cnx, $"""
            SELECT ADES, AUNITE, APVENT, AREMPL, {string.Join(", ", descriptions)} FROM {b}.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?
            """, [societe, article, indice]))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await rd.ReadAsync(ct)) return null;
            a = new ArticleProforma(rd.Texte(0), Texte(rd, 4), rd.Texte(1), rd.Nombre(2), rd.Texte(3) == "C");
        }
        await using (var cmd = Commande(cnx, $"""
            SELECT ALDES, {string.Join(", ", descriptions)} FROM {b}.SPF021 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ? AND ALANGUE = ?
            """, [societe, article, indice, langue == "" ? " " : langue]))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            if (await rd.ReadAsync(ct))
            {
                var texte = Texte(rd, 1);
                a = a with { Designation = rd.Texte(0) == "" ? a.Designation : rd.Texte(0), Texte = texte == "" ? a.Texte : texte };
            }
        return a;
    }

    public async Task<decimal> TauxTvaAsync(int societe, string codeLigne, DateOnly date, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await TauxTvaAsync(cnx, societe, codeLigne, date, ct);
    }

    // Contrôles d'existence (Controle_Entete, Controle_Grille) ; articles : nouveaux ou changés seulement pour la clôture (A3 corrigé :
    // le WinDev ne refusait jamais un article clôturé) ; premier message d'erreur, ou null
    public async Task<string?> ControlerReferencesAsync(int societe, SaisieProforma s, ISet<string> articlesConnus, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        Task<bool> Existe(string sql, params object?[] valeurs) => ProformasDb2.Existe(cnx, null, sql, ct, valeurs);
        if (!s.Modification)
        {
            if (s.Tiers.EstProspect && !await Existe($"SELECT 1 FROM {b}.AX00F WHERE RSOC = ? AND RPROSP = ? AND DTAG <> '*'", societe, s.Tiers.Prospect))
                return "Le prospect n'existe pas.";
            if (!s.Tiers.EstProspect && !await Existe($"SELECT 1 FROM {b}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ? AND CTAG <> '*'",
                    societe, s.Tiers.CompteGeneral, s.Tiers.CompteClient))
                return "Le client n'existe pas.";
        }
        if (s.ModesReglement.All(m => m.Code != s.ModeReglement)) return "Le mode de règlement n'existe pas.";
        if (s.CodesLigneVente.All(c => c.Code != s.CodeLigneVente)) return "Le code ligne vente n'existe pas.";
        if (s.Transporteur is > 0 && !await Existe($"SELECT 1 FROM {b}.B200F WHERE RSOC = ? AND RTRANS = ? AND MTAG <> '*'", societe, s.Transporteur))
            return "Le transporteur n'existe pas.";
        if (s.Adresse.Pays != "" && !await Existe($"SELECT 1 FROM {b}.AA00081 WHERE RSOC = ? AND RTABLE = 'PY' AND RARG = ?", societe, s.Adresse.Pays))
            return "Le code pays n'existe pas.";
        // État des articles, lus par paquets de 50
        var etats = new Dictionary<string, string>();
        foreach (var paquet in s.Lignes.Select(l => (l.Article, l.Indice)).Distinct().Chunk(50))
        {
            await using var cmd = Commande(cnx, $"""
                SELECT AARTIC, AINDIC, AREMPL FROM {b}.SPF010 WHERE RSOC = ? AND ({string.Join(" OR ", paquet.Select(_ => "(AARTIC = ? AND AINDIC = ?)"))})
                """, [societe, .. paquet.SelectMany(x => new object?[] { x.Article, x.Indice })]);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct)) etats[$"{rd.Texte(0)}|{rd.Texte(1)}"] = rd.Texte(2);
        }
        for (var i = 0; i < s.Lignes.Count; i++)
        {
            var l = s.Lignes[i];
            if (!etats.TryGetValue(l.CleArticle, out var etat)) return $"Ligne {i + 1} : l'article {l.Article}{(l.Indice != "" ? $" / {l.Indice}" : "")} n'existe pas.";
            if (etat == "C" && !articlesConnus.Contains(l.CleArticle)) return $"Ligne {i + 1} : l'article est clôturé.";
        }
        return null;
    }

    // Nouvelle proforma (création ou copie) : n° du compteur AA00082 'FP' (R2), puis en-tête, lignes, textes et pied
    public async Task<int> CreerAsync(int societe, string profil, SaisieProforma s, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var validee = false;
        try
        {
            int numero;
            // Un n° déjà pris (proforma créée hors compteur) est sauté
            do
            {
                if (await Executer(cnx, tx, $"UPDATE {b}.AA00082 SET TNUM = TNUM + 1 WHERE RSOC = ? AND RTABLE = 'FP' AND RARG = ' '", ct, societe) != 1)
                    throw new RegleMetierException("Le compteur des proformas (table AA00082 « FP ») n'existe pas pour cette société.");
                await using var cmd = Commande(cnx, tx, $"SELECT TNUM FROM {b}.AA00082 WHERE RSOC = ? AND RTABLE = 'FP' AND RARG = ' '", [societe]);
                numero = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
                if (numero > 999_999) throw new RegleMetierException("Le compteur des proformas a atteint 999 999.");
            } while (await Existe(cnx, tx, $"SELECT 1 FROM {b}.PRO200 WHERE RSOC = ? AND RPROFO = ?", ct, societe, numero));

            var (colonnes, valeurs) = ValeursEntete(s);
            await Executer(cnx, tx, $"""
                INSERT INTO {b}.PRO200 (RSOC, RPROFO, {string.Join(", ", colonnes)}, CCPROF)
                VALUES (?, ?, {string.Join(", ", colonnes.Select(_ => "?"))}, ?)
                """, ct, [societe, numero, .. valeurs, profil.ToUpperInvariant()]);
            await EcrireLignesAsync(cnx, tx, societe, numero, s, ct);
            await tx.CommitAsync(ct);
            validee = true;
            return numero;
        }
        finally
        {
            if (!validee) await tx.RollbackAsync(CancellationToken.None);
        }
    }

    // R11 : en-tête mis à jour, lignes, textes et pied réécrits ; refusé si la proforma a changé depuis l'ouverture. ÉCART : le
    // profil créateur CCPROF (filtre « mes proformas ») est gardé ; le WinDev y écrivait le profil de la dernière modification
    public async Task<ResultatEcriture> ModifierAsync(int societe, SaisieProforma s, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var validee = false;
        try
        {
            // En-tête verrouillé jusqu'à la fin de la transaction
            if (await Executer(cnx, tx, $"UPDATE {b}.PRO200 SET PRCDE = PRCDE WHERE RSOC = ? AND RPROFO = ?", ct, societe, s.Numero) != 1)
                return ResultatEcriture.Modifiee;
            if (await EmpreinteAsync(cnx, tx, societe, s.Numero, ct) != s.Origine) return ResultatEcriture.Modifiee;
            if (await Existe(cnx, tx, $"SELECT 1 FROM {b}.PRO200 WHERE RSOC = ? AND RPROFO = ? AND PRCDE = 'O'", ct, societe, s.Numero))
                return ResultatEcriture.PasseeEnCommande;
            var (colonnes, valeurs) = ValeursEntete(s);
            await Executer(cnx, tx, $"""
                UPDATE {b}.PRO200 SET {string.Join(", ", colonnes.Select(c => $"{c} = ?"))} WHERE RSOC = ? AND RPROFO = ?
                """, ct, [.. valeurs, societe, s.Numero]);
            await SupprimerContenuAsync(cnx, tx, societe, s.Numero, ct);
            await EcrireLignesAsync(cnx, tx, societe, s.Numero, s, ct);
            await tx.CommitAsync(ct);
            validee = true;
            return ResultatEcriture.Fait;
        }
        finally
        {
            if (!validee) await tx.RollbackAsync(CancellationToken.None);
        }
    }

    // R4 : en-tête, lignes, textes et pied ; une proforma passée en commande n'est pas supprimée (A13) ; null : elle n'existe pas
    public async Task<ResultatEcriture?> SupprimerAsync(int societe, int numero, CancellationToken ct)
    {
        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var validee = false;
        try
        {
            if (await Executer(cnx, tx, $"UPDATE {b}.PRO200 SET PRCDE = PRCDE WHERE RSOC = ? AND RPROFO = ?", ct, societe, numero) != 1) return null;
            if (await Existe(cnx, tx, $"SELECT 1 FROM {b}.PRO200 WHERE RSOC = ? AND RPROFO = ? AND PRCDE = 'O'", ct, societe, numero))
                return ResultatEcriture.PasseeEnCommande;
            await SupprimerContenuAsync(cnx, tx, societe, numero, ct);
            await Executer(cnx, tx, $"DELETE FROM {b}.PRO200 WHERE RSOC = ? AND RPROFO = ?", ct, societe, numero);
            await tx.CommitAsync(ct);
            validee = true;
            return ResultatEcriture.Fait;
        }
        finally
        {
            if (!validee) await tx.RollbackAsync(CancellationToken.None);
        }
    }

    private static (string[] Colonnes, object?[] Valeurs) ValeursEntete(SaisieProforma s)
    {
        var d = s.Date!.Value;
        var c = s.DateCommande;
        var a = s.Adresse;
        object?[] valeurs =
        [
            s.Tiers.CompteGeneral, s.Tiers.CompteClient, s.Tiers.Prospect, d.Year, d.Month, d.Day, s.ReferenceCommande, c?.Year ?? 0, c?.Month ?? 0, c?.Day ?? 0,
            s.ModeReglement, s.DelaiReglement, s.JourReglement, s.Transporteur ?? 0, s.TypePort, a.FormeJuridique, a.RaisonSociale, a.Rue1, a.Rue2,
            a.Rue3, a.Rue4, a.CodePostal, a.Ville, a.Pays, s.ObservationIncoterm, s.MentionReglement == "" ? " " : s.MentionReglement,
        ];
        return (ColonnesEntete, valeurs);
    }

    private async Task EcrireLignesAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, int numero, SaisieProforma s, CancellationToken ct)
    {
        var b = Bib;
        for (var i = 0; i < s.Lignes.Count; i++)
        {
            var l = s.Lignes[i];
            await Executer(cnx, tx, $"""
                INSERT INTO {b}.PRO200D (RSOC, RPROFO, DNNLIG, DNCLIG, DNART, DNIND, DNDESA, DNQTEC, DNPUS, DNUV, DNMTHT, DNOPT2)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
                """, ct, societe, numero, i + 1, s.CodeLigneVente, l.Article, l.Indice, l.Designation, l.Quantite ?? 0, l.Gratuite ? 0m : l.PrixUnitaire ?? 0,
                l.Unite, ReglesProforma.Montant(l, s.Unites), l.Gratuite ? "O" : "N");
            var texte = ReglesProforma.Lignes(l.Texte);
            if (texte.Count == 0) continue;
            await Executer(cnx, tx, $"""
                INSERT INTO {b}.PRO200T (RSOC, RPROFO, DNNLIG, {string.Join(", ", Colonnes19())}) VALUES (?, ?, ?, {string.Join(", ", Enumerable.Repeat("?", 19))})
                """, ct, [societe, numero, i + 1, .. Enumerable.Range(0, 19).Select(j => j < texte.Count ? texte[j] : "")]);
        }
        var pied = ReglesProforma.Lignes(s.Pied);
        for (var i = 0; i < pied.Count; i++)
            await Executer(cnx, tx, $"INSERT INTO {b}.PRO201 (RSOC, RPROFO, FDTLIG, FDTXT) VALUES (?, ?, ?, ?)", ct, societe, numero, i + 1, pied[i]);
    }

    private async Task SupprimerContenuAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, int numero, CancellationToken ct)
    {
        foreach (var table in new[] { "PRO200D", "PRO200T", "PRO201" })
            await Executer(cnx, tx, $"DELETE FROM {Bib}.{table} WHERE RSOC = ? AND RPROFO = ?", ct, societe, numero);
    }

    // Toutes les zones de la proforma (en-tête, lignes, textes, pied) ; null si elle n'existe pas
    private async Task<string?> EmpreinteAsync(OdbcConnection cnx, OdbcTransaction? tx, int societe, int numero, CancellationToken ct)
    {
        var b = Bib;
        var e = new StringBuilder();
        async Task<int> Ajouter(string sql)
        {
            await using var cmd = Commande(cnx, tx, sql, [societe, numero]);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            var n = 0;
            while (await rd.ReadAsync(ct))
            {
                n++;
                for (var i = 0; i < rd.FieldCount; i++) e.Append(rd.IsDBNull(i) ? "" : Convert.ToString(rd.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)).Append('\u001f');
                e.Append('\u001e');
            }
            e.Append('\u001d');
            return n;
        }
        if (await Ajouter($"SELECT {string.Join(", ", ColonnesEntete)}, CCPROF, PRCDE FROM {b}.PRO200 WHERE RSOC = ? AND RPROFO = ?") == 0) return null;
        await Ajouter($"SELECT * FROM {b}.PRO200D WHERE RSOC = ? AND RPROFO = ? ORDER BY DNNLIG");
        await Ajouter($"SELECT * FROM {b}.PRO200T WHERE RSOC = ? AND RPROFO = ? ORDER BY DNNLIG");
        await Ajouter($"SELECT * FROM {b}.PRO201 WHERE RSOC = ? AND RPROFO = ? ORDER BY FDTLIG");
        return e.ToString();
    }

    private static async Task<int> Executer(OdbcConnection cnx, OdbcTransaction tx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = Commande(cnx, tx, sql, valeurs);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<bool> Existe(OdbcConnection cnx, OdbcTransaction? tx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = Commande(cnx, tx, sql, valeurs);
        return await cmd.ExecuteScalarAsync(ct) is not null;
    }

    private static OdbcCommand Commande(OdbcConnection cnx, OdbcTransaction? tx, string sql, object?[] valeurs)
    {
        var cmd = Commande(cnx, sql, valeurs);
        cmd.Transaction = tx;
        return cmd;
    }
}

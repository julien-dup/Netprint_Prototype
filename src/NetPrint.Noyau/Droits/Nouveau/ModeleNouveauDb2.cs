using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Noyau.Droits.Nouveau;

// Une ligne de DRTHIS telle qu'elle est en base (identifiants, pas encore de noms)
public sealed record LigneHistorique(int Id, DateTime Date, string Auteur, string Action, string Sujet, string Avant, string Apres,
    int? Utilisateur, int? Societe, int? Service);

// Ce qu'une écriture de la reprise a fait
public sealed record BilanReprise(int UtilisateursCrees, int UtilisateursGardes, int UtilisateursRetires, int ServicesCrees, int ServicesGardes,
    int ServicesRetires, int Presences, int Affectations, int DroitsDeService, int Exceptions);

// =====================================================================
// Tables du nouveau modèle de droits : DRTUTI, DRTPRE, DRTSRV, DRTSRD, DRTAFF, DRTEXC, DRTHIS, et DRTRES (droits résultants publiés)
// (script db/db2/20261208-1700_DRT_modele_de_droits.sql), journalisées : chaque écriture part en transaction.
// La reprise se rejoue par fusion : un utilisateur ou un service déjà repris est retrouvé par son origine (« AI00F:… ») et
// garde son identifiant ; ce qu'il porte (présences, affectations, exceptions, droits du service) est réécrit ; ceux qui ont
// disparu de l'ancien système sont retirés. Ce qui a été créé dans le web (origine vide) n'est pas touché. Dès qu'un
// changement a été fait à l'administration, la reprise est refusée : elle écraserait ce changement.
// =====================================================================
// cache : le modèle gardé en mémoire par l'application (position « Nouveau »), vidé après chaque écriture validée ;
// nouveau : position de l'interrupteur figée au démarrage (null : lue dans la configuration, pour les tests et les outils)
internal sealed class ModeleNouveauDb2(IConfiguration config, CacheModeleNouveau? cache = null, bool? nouveau = null)
{
    private bool PositionNouveau => nouveau ?? ReglagesDroits.NouveauDemande(config);
    internal bool EnPositionNouveau => PositionNouveau;

    private const string OrigineReprise = "AI00F:%";
    private const string ActionReprise = "R";   // action d'historique de la reprise ; toute autre action = changement d'administration

    private string Bib => BaseDb2.Bibliotheque(config);

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return cnx;
    }

    private static OdbcCommand Commande(OdbcConnection cnx, OdbcTransaction? tx, string sql, params object?[] valeurs)
    {
        var cmd = cnx.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return cmd;
    }

    private static async Task<List<T>> ListeAsync<T>(OdbcConnection cnx, OdbcTransaction? tx, string sql, Func<System.Data.Common.DbDataReader, T> ligne,
        CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = Commande(cnx, tx, sql, valeurs);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<T>();
        while (await rd.ReadAsync(ct)) liste.Add(ligne(rd));
        return liste;
    }

    private static async Task<int> ExecuterAsync(OdbcConnection cnx, OdbcTransaction tx, string sql, CancellationToken ct, params object?[] valeurs)
    {
        await using var cmd = Commande(cnx, tx, sql, valeurs);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    // ------------------------------------------------------------------
    // Lecture du modèle entier (reprise, administration ; la lecture par utilisateur viendra avec la position Nouveau)
    // ------------------------------------------------------------------
    public async Task<ModeleNouveau> LireAsync(CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await LireAsync(cnx, null, ct);
    }

    private async Task<ModeleNouveau> LireAsync(OdbcConnection cnx, OdbcTransaction? tx, CancellationToken ct)
    {
        var b = Bib;
        var m = new ModeleNouveau();
        m.Utilisateurs.AddRange(await ListeAsync(cnx, tx, $"SELECT UID, UNOM, UACTIF, UORIG, UINI, UFAB, UMEL, UMELE FROM {b}.DRTUTI ORDER BY UID",
            rd => new UtilisateurModele(rd.Entier(0), rd.Texte(1), rd.Texte(2) == "O", rd.Texte(3), rd.Texte(4), rd.Texte(5) == "O", rd.Texte(6), rd.Texte(7)), ct));   // actif seulement si « O »
        m.Presences.AddRange(await ListeAsync(cnx, tx, $"SELECT UID, RSOC, UCODE, RREPR, UPORTE FROM {b}.DRTPRE ORDER BY UID, RSOC",
            rd => new PresenceSociete(rd.Entier(0), rd.Entier(1), rd.Texte(2), rd.IsDBNull(3) ? null : rd.Entier(3), LirePortee(rd.Texte(4))), ct));
        m.Services.AddRange(await ListeAsync(cnx, tx, $"SELECT SID, SNOM, SLIMIT, SORIG FROM {b}.DRTSRV ORDER BY SID",
            rd => new ServiceModele(rd.Entier(0), rd.Texte(1), rd.Texte(2) == "O", rd.Texte(3)), ct));
        m.DroitsDeService.AddRange(await ListeAsync(cnx, tx, $"SELECT SID, DCODE, DNIV FROM {b}.DRTSRD ORDER BY SID, DCODE",
            rd => new DroitDeService(rd.Entier(0), rd.Texte(1), (NiveauService)rd.Entier(2)), ct));
        m.Affectations.AddRange(await ListeAsync(cnx, tx, $"SELECT UID, RSOC, SID, ANIV FROM {b}.DRTAFF ORDER BY UID, RSOC, SID",
            rd => new Affectation(rd.Entier(0), rd.Entier(1), rd.Entier(2), (NiveauService)rd.Entier(3)), ct));
        m.Exceptions.AddRange(await ListeAsync(cnx, tx, $"SELECT UID, RSOC, DCODE, ESENS FROM {b}.DRTEXC ORDER BY UID, RSOC, DCODE",
            rd => new ExceptionDroit(rd.Entier(0), rd.Entier(1), rd.Texte(2), rd.Texte(3) == "+"), ct));
        return m;
    }

    private static PorteeReglee LirePortee(string code) => code switch
    {
        "M" => PorteeReglee.MesDossiers,
        "T" => PorteeReglee.TousLesDossiers,
        _ => PorteeReglee.ParDefaut,
    };

    private static string EcrirePortee(PorteeReglee portee) => portee switch
    {
        PorteeReglee.MesDossiers => "M",
        PorteeReglee.TousLesDossiers => "T",
        _ => " ",
    };

    // Lignes d'historique d'une période, les plus récentes d'abord ; au plus « max » lignes (l'appelant en demande une de
    // plus que son garde-fou pour savoir s'il y en avait davantage)
    public async Task<List<LigneHistorique>> LireHistoriqueAsync(DateTime du, DateTime avant, int max, CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await ListeAsync(cnx, null,
            $"SELECT HID, HDATE, HAUTEUR, HACTION, HSUJET, HAVANT, HAPRES, HUID, HRSOC, HSID FROM {Bib}.DRTHIS WHERE HDATE >= ? AND HDATE < ? "
            + $"ORDER BY HDATE DESC, HID DESC FETCH FIRST {Math.Clamp(max, 1, 100_000)} ROWS ONLY",
            rd => new LigneHistorique(rd.Entier(0), Convert.ToDateTime(rd.GetValue(1)), rd.Texte(2), rd.Texte(3), rd.Texte(4), rd.Texte(5), rd.Texte(6),
                rd.IsDBNull(7) ? null : rd.Entier(7), rd.IsDBNull(8) ? null : rd.Entier(8), rd.IsDBNull(9) ? null : rd.Entier(9)), ct, du, avant);
    }

    // Dernière reprise écrite (date, auteur, bilan) ; null = jamais
    public async Task<LigneHistorique?> DerniereRepriseAsync(CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        return (await ListeAsync(cnx, null,
            $"SELECT HID, HDATE, HAUTEUR, HACTION, HSUJET, HAVANT, HAPRES FROM {Bib}.DRTHIS WHERE HACTION = ? ORDER BY HDATE DESC, HID DESC FETCH FIRST 1 ROW ONLY",
            rd => new LigneHistorique(rd.Entier(0), Convert.ToDateTime(rd.GetValue(1)), rd.Texte(2), rd.Texte(3), rd.Texte(4), rd.Texte(5), rd.Texte(6), null, null, null),
            ct, ActionReprise)).FirstOrDefault();
    }

    // Date du premier changement fait à l'administration (toute action d'historique autre que la reprise) ; null = aucun
    public async Task<DateTime?> AdministreDepuisAsync(CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await AdministreDepuisAsync(cnx, null, ct);
    }

    private async Task<DateTime?> AdministreDepuisAsync(OdbcConnection cnx, OdbcTransaction? tx, CancellationToken ct)
    {
        await using var cmd = Commande(cnx, tx, $"SELECT MIN(HDATE) FROM {Bib}.DRTHIS WHERE HACTION <> ?", ActionReprise);
        var date = await cmd.ExecuteScalarAsync(ct);
        return date is null or DBNull ? null : Convert.ToDateTime(date);
    }

    // Changements d'administration enregistrés depuis la dernière reprise (ou depuis toujours) : ce qu'une reprise forcée
    // peut écraser, pour l'avertissement de l'écran
    public async Task<(int Nombre, DateTime? Depuis)> ChangementsDepuisRepriseAsync(CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await ChangementsDepuisRepriseAsync(cnx, null, ct);
    }

    private async Task<(int Nombre, DateTime? Depuis)> ChangementsDepuisRepriseAsync(OdbcConnection cnx, OdbcTransaction? tx, CancellationToken ct)
    {
        var b = Bib;
        return (await ListeAsync(cnx, tx,
            $"SELECT COUNT(*), MIN(HDATE) FROM {b}.DRTHIS WHERE HACTION <> ? AND HID > COALESCE((SELECT MAX(HID) FROM {b}.DRTHIS WHERE HACTION = ?), 0)",
            rd => (rd.Entier(0), rd.IsDBNull(1) ? (DateTime?)null : rd.GetDateTime(1)), ct, ActionReprise, ActionReprise)).First();
    }

    // Reprise forcée : un code que l'ancien système donne sur une société et qu'un utilisateur créé dans NetPrint porte déjà.
    // La reprise ne touche pas à cet utilisateur et ne peut pas écrire deux fois le code : elle refuse, en les nommant.
    internal static string? CodesDejaPris(IEnumerable<(int Societe, string Code, string Nom)> creesDansNetPrint, ModeleNouveau repris)
    {
        var voulus = repris.Presences.Select(p => (p.Societe, Code: p.Code.Trim().ToUpperInvariant())).ToHashSet();
        var pris = creesDansNetPrint.Where(c => voulus.Contains((c.Societe, c.Code.Trim().ToUpperInvariant())))
            .OrderBy(c => c.Societe).ThenBy(c => c.Code, StringComparer.Ordinal).ToList();
        if (pris.Count == 0) return null;
        return "La reprise n'a pas été écrite : l'ancien système donne des codes déjà portés par des utilisateurs créés dans NetPrint ("
               + string.Join(", ", pris.Take(10).Select(c => $"{c.Code.Trim()} sur la société {c.Societe} : « {c.Nom.Trim()} »"))
               + (pris.Count > 10 ? $", et {pris.Count - 10} autre(s)" : "")
               + "). Changez leur code ou retirez-les de ces sociétés, puis recommencez.";
    }

    // ------------------------------------------------------------------
    // Écriture de la reprise (rejouable, par fusion sur l'origine)
    // forcer : écrite même si les droits sont administrés dans NetPrint. Ce qui vient de l'ancien système (utilisateurs et
    // services d'origine AI00F) est réécrit d'après lui : les sociétés, services, exceptions, portées, noms et mails changés
    // dans l'espace Administration sont perdus pour eux. Les utilisateurs et services créés dans NetPrint sont gardés.
    // ------------------------------------------------------------------
    public async Task<BilanReprise> EcrireRepriseAsync(ModeleNouveau repris, string auteur, bool forcer = false, CancellationToken ct = default)
    {
        if (repris.Erreurs() is { Count: > 0 } erreurs)
            throw new InvalidOperationException("Modèle de droits incohérent, reprise non écrite : " + string.Join(" ", erreurs.Take(10)));
        if (repris.Utilisateurs.FirstOrDefault(u => !u.Origine.StartsWith("AI00F:", StringComparison.Ordinal)) is { } sansOrigine)
            throw new InvalidOperationException($"Utilisateur sans origine dans la reprise : {sansOrigine.Nom}.");
        if (repris.Services.FirstOrDefault(s => !s.Origine.StartsWith("AI00F:", StringComparison.Ordinal)) is { } serviceSansOrigine)
            throw new InvalidOperationException($"Service sans origine dans la reprise : {serviceSansOrigine.Nom}.");

        var b = Bib;
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = cnx.BeginTransaction();
        try
        {
            // Pas de verrou de table (sur l'IBM i il survit à la transaction quand la connexion retourne dans la réserve, et la
            // reprise suivante se bloquerait elle-même). Deux reprises en même temps : l'origine est unique, la seconde échoue et
            // s'annule. Reprise et changement d'administration en même temps : le changement écrit sa ligne d'historique dans sa
            // transaction, et la reprise revérifie juste avant de valider.
            await ExecuterAsync(cnx, tx, $"UPDATE {b}.DRTSRV SET SLIMIT = SLIMIT", ct);   // même verrou que les écritures d'administration
            var ecrases = 0;
            if (forcer)
            {
                ecrases = (await ChangementsDepuisRepriseAsync(cnx, tx, ct)).Nombre;
                var portes = await ListeAsync(cnx, tx,
                    $"SELECT P.RSOC, P.UCODE, U.UNOM FROM {b}.DRTPRE P JOIN {b}.DRTUTI U ON U.UID = P.UID WHERE COALESCE(U.UORIG, '') NOT LIKE ?",
                    rd => (rd.Entier(0), rd.Texte(1), rd.Texte(2)), ct, OrigineReprise);
                if (CodesDejaPris(portes, repris) is { } refus) throw new RegleMetierException(refus);
            }
            else await RefuserSiAdministreAsync(cnx, tx, ct);

            // Ce que portaient les utilisateurs et services déjà repris est réécrit (les affectations et exceptions suivent les présences)
            await ExecuterAsync(cnx, tx, $"DELETE FROM {b}.DRTPRE WHERE UID IN (SELECT UID FROM {b}.DRTUTI WHERE UORIG LIKE ?)", ct, OrigineReprise);
            await ExecuterAsync(cnx, tx, $"DELETE FROM {b}.DRTSRD WHERE SID IN (SELECT SID FROM {b}.DRTSRV WHERE SORIG LIKE ?)", ct, OrigineReprise);

            // ---- Utilisateurs : gardés (même origine), créés, retirés ----
            var dejaLa = await OriginesAsync(cnx, tx, $"SELECT UORIG, UID FROM {b}.DRTUTI WHERE UORIG LIKE ?", ct);
            int crees = 0, gardes = 0;
            foreach (var u in repris.Utilisateurs)
            {
                if (dejaLa.ContainsKey(u.Origine))
                {
                    gardes++;   // identifiant, état actif et dernière connexion conservés
                    await ExecuterAsync(cnx, tx, $"UPDATE {b}.DRTUTI SET UNOM = ?, UINI = ?, UFAB = ?, UMEL = ?, UMELE = ? WHERE UORIG = ?", ct,
                        Tronquer(u.Nom, 80), Tronquer(u.Initiales, 3), u.Fabricant ? "O" : "N", Tronquer(u.Mel, 80), Tronquer(u.MelExterne, 80), u.Origine);
                }
                else
                {
                    crees++;
                    await ExecuterAsync(cnx, tx, $"INSERT INTO {b}.DRTUTI (UNOM, UACTIF, UORIG, UINI, UFAB, UMEL, UMELE) VALUES (?, 'O', ?, ?, ?, ?, ?)", ct,
                        Tronquer(u.Nom, 80), u.Origine, Tronquer(u.Initiales, 3), u.Fabricant ? "O" : "N", Tronquer(u.Mel, 80), Tronquer(u.MelExterne, 80));
                }
            }
            var origines = repris.Utilisateurs.Select(u => u.Origine).ToHashSet(StringComparer.Ordinal);
            var retires = 0;
            foreach (var disparu in dejaLa.Where(d => !origines.Contains(d.Key)))
                retires += await ExecuterAsync(cnx, tx, $"DELETE FROM {b}.DRTUTI WHERE UID = ?", ct, disparu.Value);
            var uid = await OriginesAsync(cnx, tx, $"SELECT UORIG, UID FROM {b}.DRTUTI WHERE UORIG LIKE ?", ct);

            // ---- Services ----
            var servicesDejaLa = await OriginesAsync(cnx, tx, $"SELECT SORIG, SID FROM {b}.DRTSRV WHERE SORIG LIKE ?", ct);
            int servicesCrees = 0, servicesGardes = 0;
            foreach (var s in repris.Services)
            {
                if (servicesDejaLa.ContainsKey(s.Origine))
                {
                    servicesGardes++;
                    await ExecuterAsync(cnx, tx, $"UPDATE {b}.DRTSRV SET SNOM = ?, SLIMIT = ? WHERE SORIG = ?", ct,
                        Tronquer(s.Nom, 60), s.MembresLimites ? "O" : "N", s.Origine);
                }
                else
                {
                    servicesCrees++;
                    await ExecuterAsync(cnx, tx, $"INSERT INTO {b}.DRTSRV (SNOM, SLIMIT, SORIG) VALUES (?, ?, ?)", ct,
                        Tronquer(s.Nom, 60), s.MembresLimites ? "O" : "N", s.Origine);
                }
            }
            var originesServices = repris.Services.Select(s => s.Origine).ToHashSet(StringComparer.Ordinal);
            var servicesRetires = 0;
            foreach (var disparu in servicesDejaLa.Where(d => !originesServices.Contains(d.Key)))
            {
                // Reprise forcée : un utilisateur créé dans NetPrint peut être affecté à ce service disparu de l'ancien système
                await ExecuterAsync(cnx, tx, $"DELETE FROM {b}.DRTAFF WHERE SID = ?", ct, disparu.Value);
                servicesRetires += await ExecuterAsync(cnx, tx, $"DELETE FROM {b}.DRTSRV WHERE SID = ?", ct, disparu.Value);
            }
            var sid = await OriginesAsync(cnx, tx, $"SELECT SORIG, SID FROM {b}.DRTSRV WHERE SORIG LIKE ?", ct);

            // ---- Ce qu'ils portent, avec les identifiants de la base ----
            var utilisateur = repris.Utilisateurs.ToDictionary(u => u.Id, u => uid[u.Origine]);
            var service = repris.Services.ToDictionary(s => s.Id, s => sid[s.Origine]);
            foreach (var p in repris.Presences)
                await ExecuterAsync(cnx, tx, $"INSERT INTO {b}.DRTPRE (UID, RSOC, UCODE, RREPR, UPORTE) VALUES (?, ?, ?, ?, ?)", ct,
                    utilisateur[p.Utilisateur], p.Societe, p.Code.Trim().ToUpperInvariant(), p.Representant, EcrirePortee(p.Portee));
            foreach (var d in repris.DroitsDeService)
                await ExecuterAsync(cnx, tx, $"INSERT INTO {b}.DRTSRD (SID, DCODE, DNIV) VALUES (?, ?, ?)", ct, service[d.Service], d.Droit, (int)d.Niveau);
            foreach (var a in repris.Affectations)
                await ExecuterAsync(cnx, tx, $"INSERT INTO {b}.DRTAFF (UID, RSOC, SID, ANIV) VALUES (?, ?, ?, ?)", ct,
                    utilisateur[a.Utilisateur], a.Societe, service[a.Service], (int)a.Niveau);
            foreach (var e in repris.Exceptions)
                await ExecuterAsync(cnx, tx, $"INSERT INTO {b}.DRTEXC (UID, RSOC, DCODE, ESENS) VALUES (?, ?, ?, ?)", ct,
                    utilisateur[e.Utilisateur], e.Societe, e.Droit, e.EnPlus ? "+" : "-");

            var bilan = new BilanReprise(crees, gardes, retires, servicesCrees, servicesGardes, servicesRetires, repris.Presences.Count,
                repris.Affectations.Count, repris.DroitsDeService.Count, repris.Exceptions.Count);
            await ExecuterAsync(cnx, tx, $"INSERT INTO {b}.DRTHIS (HAUTEUR, HACTION, HSUJET, HAPRES) VALUES (?, ?, ?, ?)", ct,
                Tronquer(auteur.Trim().ToUpperInvariant(), 10), ActionReprise,
                forcer ? "Reprise forcée de l'ancien système" : "Reprise de l'ancien système",
                Tronquer((forcer ? $"forcée après {ecrases} changement(s) d'administration ; " : "") + $"utilisateurs {crees} créés, {gardes} gardés, {retires} retirés ; services {servicesCrees} créés, {servicesGardes} gardés, "
                         + $"{servicesRetires} retirés ; {bilan.Presences} présences, {bilan.Affectations} affectations, {bilan.DroitsDeService} droits de "
                         + $"service, {bilan.Exceptions} exceptions", 400));
            if (!forcer) await RefuserSiAdministreAsync(cnx, tx, ct);   // un changement d'administration validé pendant la reprise l'annule
            await PublierDroitsResultantsAsync(cnx, tx, ct);
            await tx.CommitAsync(ct);
            cache?.Vider();
            return bilan;
        }
        catch (OdbcException ex) when (ex.Errors.Cast<OdbcError>().Any(e => e.SQLState == "23505" || e.NativeError == -803))
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw new RegleMetierException("La reprise n'a pas été écrite : une autre reprise, ou un changement des droits, est en cours. Réessayez.");
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    // ------------------------------------------------------------------
    // Changements d'administration, sur (utilisateur, société) ou sur un service : le modèle est relu dans la transaction,
    // « calculer » en déduit les changements (et refuse par exception), chacun est écrit puis tracé dans DRTHIS, action M.
    // Verrou : toute écriture d'administration, et la reprise, commencent par verrouiller les services (mise à jour à vide
    // de DRTSRV : verrous de lignes, rendus à la validation, pas un LOCK TABLE). Elles passent donc l'une derrière l'autre,
    // et la seconde relit le modèle après la première : c'est ce qui garantit « dernier administrateur » et la détection
    // d'un réglage changé entre-temps (faite par « calculer »). Un verrou par société ne suffirait pas : un changement de
    // service peut retirer un droit sur toutes les sociétés. Rien de mis à jour ou clé en double : tout est annulé.
    // Rien ne s'écrit avant la première reprise (DRTSRV vide ne verrouillerait rien, et la ligne M fermerait la reprise
    // avant qu'elle ait eu lieu).
    // ------------------------------------------------------------------
    private const string ActionModification = "M";
    private const string MessageConcurrence = "Ces droits ont été modifiés entre-temps : rouvrez la fiche.";

    public Task<int> EcrireChangementsAsync(int utilisateur, int societe, string auteur, int societeAuteur,
        Func<ModeleNouveau, IReadOnlyList<ChangementDroits>> calculer, CancellationToken ct = default) =>
        EcrireAsync(utilisateur, societe, null, auteur, societeAuteur, calculer, ct);

    // Changements de l'identité d'un utilisateur (commune au serveur) : HUID renseigné, pas de société
    public Task<int> EcrireChangementsUtilisateurAsync(int utilisateur, string auteur, int societeAuteur,
        Func<ModeleNouveau, IReadOnlyList<ChangementDroits>> calculer, CancellationToken ct = default) =>
        EcrireAsync(utilisateur, null, null, auteur, societeAuteur, calculer, ct);

    // Crée un utilisateur (actif, sans société : il n'a encore aucun accès) et renvoie son identifiant
    // presence : société où le placer dans la même transaction, avec son code (tracée comme tout ajout de société)
    public async Task<int> CreerUtilisateurAsync(IdentiteUtilisateur identite, string auteur, int societeAuteur, Action<ModeleNouveau> controler, CancellationToken ct = default,
        (int Societe, string Code)? presence = null)
    {
        var b = Bib;
        auteur = auteur.Trim().ToUpperInvariant();
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = cnx.BeginTransaction();
        try
        {
            await VerrouillerAdministrationAsync(cnx, tx, ct);
            var m = await LireAsync(cnx, tx, ct);
            controler(m);
            var auteurUid = m.Presences.FirstOrDefault(p => p.Societe == societeAuteur && p.Code.Trim().ToUpperInvariant() == auteur)?.Utilisateur;
            await using var cmd = Commande(cnx, tx,
                $"SELECT UID FROM FINAL TABLE (INSERT INTO {b}.DRTUTI (UNOM, UACTIF, UINI, UFAB, UMEL, UMELE) VALUES (?, 'O', ?, ?, ?, ?))",
                Tronquer(identite.Nom, 80), Tronquer(identite.Initiales, 3), identite.Fabricant ? "O" : "N", Tronquer(identite.Mel, 80), Tronquer(identite.MelExterne, 80));
            var uid = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
            await ExecuterAsync(cnx, tx,
                $"INSERT INTO {b}.DRTHIS (HAUTEUR, HACTION, HSUJET, HAVANT, HAPRES, HAUTUID, HUID) VALUES (?, ?, 'Utilisateur créé', '', ?, ?, ?)", ct,
                Tronquer(auteur, 10), ActionModification, Tronquer(identite.Nom, 4000), auteurUid, uid);
            if (presence is { } ou)
            {
                var ajout = new ChangementDroits.SocieteAjoutee(ou.Code, null);
                await ExecuterAsync(cnx, tx, $"INSERT INTO {b}.DRTPRE (UID, RSOC, UCODE, RREPR, UPORTE) VALUES (?, ?, ?, ?, ' ')", ct, uid, ou.Societe, ou.Code, null);
                await ExecuterAsync(cnx, tx,
                    $"INSERT INTO {b}.DRTHIS (HAUTEUR, HACTION, HSUJET, HAVANT, HAPRES, HAUTUID, HUID, HRSOC) VALUES (?, ?, ?, ?, ?, ?, ?, ?)", ct,
                    Tronquer(auteur, 10), ActionModification, Tronquer(ajout.Sujet, 80), ajout.Avant, Tronquer(ajout.Apres, 4000), auteurUid, uid, ou.Societe);
            }
            await PublierDroitsResultantsAsync(cnx, tx, ct);
            await tx.CommitAsync(ct);
            cache?.Vider();
            return uid;
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    // Colonnes de DRTUTI qu'un changement d'identité peut écrire (le nom de colonne ne vient jamais d'ailleurs)
    private static readonly HashSet<string> ColonnesIdentite = new(StringComparer.Ordinal) { "UNOM", "UINI", "UFAB", "UMEL", "UMELE", "UACTIF" };

    // Changements d'un service (commun au serveur) : même transaction, même historique, HSID renseigné
    public Task<int> EcrireChangementsServiceAsync(int service, string auteur, int societeAuteur,
        Func<ModeleNouveau, IReadOnlyList<ChangementDroits>> calculer, CancellationToken ct = default) =>
        EcrireAsync(null, null, service, auteur, societeAuteur, calculer, ct);

    // Crée un service vide (aucun droit, aucun membre) et renvoie son identifiant ; « controler » refuse par exception
    public Task<int> CreerServiceAsync(string nom, string auteur, int societeAuteur, Action<ModeleNouveau> controler, CancellationToken ct = default) =>
        CreerServiceAsync(auteur, societeAuteur, m =>
        {
            controler(m);
            return new ServiceACreer(nom, false, [], nom);
        }, ct);

    // Crée un service sans membre, avec ses droits (copie d'un autre service) ; « preparer » refuse par exception.
    // Une seule ligne d'historique, « Service créé » : Trace dit d'où il vient et ce qu'il donne.
    public async Task<int> CreerServiceAsync(string auteur, int societeAuteur, Func<ModeleNouveau, ServiceACreer> preparer, CancellationToken ct = default)
    {
        var b = Bib;
        auteur = auteur.Trim().ToUpperInvariant();
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = cnx.BeginTransaction();
        try
        {
            await VerrouillerAdministrationAsync(cnx, tx, ct);
            var m = await LireAsync(cnx, tx, ct);
            var voulu = preparer(m);
            var auteurUid = m.Presences.FirstOrDefault(p => p.Societe == societeAuteur && p.Code.Trim().ToUpperInvariant() == auteur)?.Utilisateur;
            await using var cmd = Commande(cnx, tx, $"SELECT SID FROM FINAL TABLE (INSERT INTO {b}.DRTSRV (SNOM, SLIMIT) VALUES (?, ?))",
                Tronquer(voulu.Nom, 60), voulu.MembresLimites ? "O" : "N");
            var sid = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
            foreach (var d in voulu.Droits)
                await ExecuterAsync(cnx, tx, $"INSERT INTO {b}.DRTSRD (SID, DCODE, DNIV) VALUES (?, ?, ?)", ct, sid, d.Droit, (int)d.Niveau);
            await ExecuterAsync(cnx, tx,
                $"INSERT INTO {b}.DRTHIS (HAUTEUR, HACTION, HSUJET, HAVANT, HAPRES, HAUTUID, HSID) VALUES (?, ?, 'Service créé', '', ?, ?, ?)", ct,
                Tronquer(auteur, 10), ActionModification, Tronquer(voulu.Trace, 4000), auteurUid, sid);
            await PublierDroitsResultantsAsync(cnx, tx, ct);
            await tx.CommitAsync(ct);
            cache?.Vider();
            return sid;
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    // Supprime un service : ses affectations (une ligne d'historique chacune, sur l'utilisateur et la société : chaque
    // administrateur la retrouve dans son journal), puis le service, dont les droits partent avec lui (ON DELETE CASCADE).
    // « controler » refuse par exception et dit le sort de chaque affectation : retirée, ou réaffectée au service
    // « cible » (au niveau Final ; si le membre y était déjà sur cette société, sa ligne y est gardée et montée au besoin).
    // Renvoie le nombre d'affectations retirées ou réaffectées.
    public async Task<int> SupprimerServiceAsync(int service, int? cible, string auteur, int societeAuteur,
        Func<ModeleNouveau, IReadOnlyList<AffectationDeplacee>> controler, CancellationToken ct = default)
    {
        var b = Bib;
        auteur = auteur.Trim().ToUpperInvariant();
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = cnx.BeginTransaction();
        try
        {
            await VerrouillerAdministrationAsync(cnx, tx, ct);
            var m = await LireAsync(cnx, tx, ct);
            var affectations = controler(m);
            var s = m.Services.First(x => x.Id == service);   // « controler » a refusé un service disparu
            var nomCible = cible is { } c ? m.Services.First(x => x.Id == c).Nom.Trim() : "";
            var auteurUid = m.Presences.FirstOrDefault(p => p.Societe == societeAuteur && p.Code.Trim().ToUpperInvariant() == auteur)?.Utilisateur;
            foreach (var d in affectations)
            {
                var a = d.Ancienne;
                if (d.Final is { } niveau && d.Existant is null)
                {
                    // Pas encore dans le service cible sur cette société : sa ligne y passe, au même niveau
                    if (await ExecuterAsync(cnx, tx, $"UPDATE {b}.DRTAFF SET SID = ?, ANIV = ? WHERE UID = ? AND RSOC = ? AND SID = ?", ct,
                            cible, (int)niveau, a.Utilisateur, a.Societe, service) != 1)
                        throw new RegleMetierException(MessageConcurrence);
                }
                else
                {
                    if (await ExecuterAsync(cnx, tx, $"DELETE FROM {b}.DRTAFF WHERE UID = ? AND RSOC = ? AND SID = ?", ct, a.Utilisateur, a.Societe, service) != 1)
                        throw new RegleMetierException(MessageConcurrence);
                    // Déjà dans le service cible, à un niveau plus bas : il y monte au niveau qu'il avait ici
                    if (d.Final is { } monte && d.Existant is { } existant && monte != existant
                        && await ExecuterAsync(cnx, tx, $"UPDATE {b}.DRTAFF SET ANIV = ? WHERE UID = ? AND RSOC = ? AND SID = ?", ct,
                            (int)monte, a.Utilisateur, a.Societe, cible) != 1)
                        throw new RegleMetierException(MessageConcurrence);
                }
                var apres = d.Final is not { } final ? "service supprimé"
                    : d.Existant is not { } deja ? $"service supprimé, réaffecté au service {nomCible} ({final.Libelle()})"
                    : deja == final ? $"service supprimé, déjà au service {nomCible} ({final.Libelle()})"
                    : $"service supprimé, au service {nomCible} : {deja.Libelle()} devient {final.Libelle()}";
                // HSID : le service qui reste quand il y en a un (son nom se lit encore dans le journal)
                await ExecuterAsync(cnx, tx,
                    $"INSERT INTO {b}.DRTHIS (HAUTEUR, HACTION, HSUJET, HAVANT, HAPRES, HAUTUID, HUID, HRSOC, HSID) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)", ct,
                    Tronquer(auteur, 10), ActionModification, Tronquer($"Service {s.Nom.Trim()}", 80), a.Niveau.Libelle(), Tronquer(apres, 4000),
                    auteurUid, a.Utilisateur, a.Societe, cible ?? service);
            }
            var droits = m.DroitsDeService.Where(d => d.Service == service).OrderBy(d => d.Droit, StringComparer.Ordinal).ToList();
            if (await ExecuterAsync(cnx, tx, $"DELETE FROM {b}.DRTSRV WHERE SID = ?", ct, service) != 1) throw new RegleMetierException(MessageConcurrence);
            await ExecuterAsync(cnx, tx,
                $"INSERT INTO {b}.DRTHIS (HAUTEUR, HACTION, HSUJET, HAVANT, HAPRES, HAUTUID, HSID) VALUES (?, ?, 'Service supprimé', ?, '', ?, ?)", ct,
                Tronquer(auteur, 10), ActionModification,
                Tronquer($"{s.Nom.Trim()} ; {affectations.Count} affectation(s) {(cible is null ? "retirée(s)" : $"réaffectée(s) au service {nomCible}")} ; droits : "
                         + (droits.Count == 0 ? "aucun" : string.Join(", ", droits.Select(d => $"{d.Droit} ({d.Niveau.Libelle()})"))), 4000),
                auteurUid, service);
            await PublierDroitsResultantsAsync(cnx, tx, ct);
            await tx.CommitAsync(ct);
            cache?.Vider();
            return affectations.Count;
        }
        catch (OdbcException ex) when (ex.Errors.Cast<OdbcError>().Any(e => e.SQLState is "23503" or "23504" or "23001" || e.NativeError is -530 or -532))
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw new RegleMetierException(MessageConcurrence);
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task<int> EcrireAsync(int? utilisateur, int? societe, int? serviceRegle, string auteur, int societeAuteur,
        Func<ModeleNouveau, IReadOnlyList<ChangementDroits>> calculer, CancellationToken ct)
    {
        var b = Bib;
        auteur = auteur.Trim().ToUpperInvariant();
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = cnx.BeginTransaction();
        try
        {
            await VerrouillerAdministrationAsync(cnx, tx, ct);
            var m = await LireAsync(cnx, tx, ct);
            var changements = calculer(m);
            var auteurUid = m.Presences.FirstOrDefault(p => p.Societe == societeAuteur && p.Code.Trim().ToUpperInvariant() == auteur)?.Utilisateur;
            foreach (var c in changements)
            {
                var service = serviceRegle;
                var soc = c.SurSociete ?? societe;
                // Une écriture bornée à une société n'en touche pas une autre ; un changement de société a toujours la sienne
                if (societe is { } bornee && soc != bornee) throw new NotSupportedException("Changement de droits hors de la société de l'écriture.");
                if (soc is null && c is ChangementDroits.PorteeChangee or ChangementDroits.ServiceAjoute or ChangementDroits.ServiceRetire
                        or ChangementDroits.NiveauChange or ChangementDroits.ExceptionAjoutee or ChangementDroits.ExceptionRetiree or ChangementDroits.SensChange
                        or ChangementDroits.SocieteAjoutee or ChangementDroits.SocieteRetiree or ChangementDroits.CodeChange or ChangementDroits.RepresentantChange)
                    throw new NotSupportedException("Changement de droits sans société.");
                var ecrites = c switch
                {
                    ChangementDroits.PorteeChangee x => await ExecuterAsync(cnx, tx, $"UPDATE {b}.DRTPRE SET UPORTE = ? WHERE UID = ? AND RSOC = ?", ct,
                        EcrirePortee(x.Portee), utilisateur, soc),
                    ChangementDroits.ServiceAjoute x => await ExecuterAsync(cnx, tx, $"INSERT INTO {b}.DRTAFF (UID, RSOC, SID, ANIV) VALUES (?, ?, ?, ?)", ct,
                        utilisateur, soc, (service = x.Service).Value, (int)x.Niveau),
                    ChangementDroits.ServiceRetire x => await ExecuterAsync(cnx, tx, $"DELETE FROM {b}.DRTAFF WHERE UID = ? AND RSOC = ? AND SID = ?", ct,
                        utilisateur, soc, (service = x.Service).Value),
                    ChangementDroits.NiveauChange x => await ExecuterAsync(cnx, tx, $"UPDATE {b}.DRTAFF SET ANIV = ? WHERE UID = ? AND RSOC = ? AND SID = ?", ct,
                        (int)x.Niveau, utilisateur, soc, (service = x.Service).Value),
                    ChangementDroits.ExceptionAjoutee x => await ExecuterAsync(cnx, tx, $"INSERT INTO {b}.DRTEXC (UID, RSOC, DCODE, ESENS) VALUES (?, ?, ?, ?)", ct,
                        utilisateur, soc, x.Droit, x.EnPlus ? "+" : "-"),
                    ChangementDroits.ExceptionRetiree x => await ExecuterAsync(cnx, tx, $"DELETE FROM {b}.DRTEXC WHERE UID = ? AND RSOC = ? AND DCODE = ?", ct,
                        utilisateur, soc, x.Droit),
                    ChangementDroits.SensChange x => await ExecuterAsync(cnx, tx, $"UPDATE {b}.DRTEXC SET ESENS = ? WHERE UID = ? AND RSOC = ? AND DCODE = ?", ct,
                        x.EnPlus ? "+" : "-", utilisateur, soc, x.Droit),
                    ChangementDroits.IdentiteChangee x when ColonnesIdentite.Contains(x.Colonne) =>
                        await ExecuterAsync(cnx, tx, $"UPDATE {b}.DRTUTI SET {x.Colonne} = ? WHERE UID = ?", ct, x.Valeur, utilisateur),
                    ChangementDroits.SocieteAjoutee x => await ExecuterAsync(cnx, tx, $"INSERT INTO {b}.DRTPRE (UID, RSOC, UCODE, RREPR, UPORTE) VALUES (?, ?, ?, ?, ' ')", ct,
                        utilisateur, soc, x.Code, x.Representant),
                    // Ses affectations et ses exceptions sur la société partent avec sa présence (ON DELETE CASCADE)
                    ChangementDroits.SocieteRetiree => await ExecuterAsync(cnx, tx, $"DELETE FROM {b}.DRTPRE WHERE UID = ? AND RSOC = ?", ct, utilisateur, soc),
                    ChangementDroits.CodeChange x => await ExecuterAsync(cnx, tx, $"UPDATE {b}.DRTPRE SET UCODE = ? WHERE UID = ? AND RSOC = ?", ct, x.Code, utilisateur, soc),
                    ChangementDroits.RepresentantChange x => await ExecuterAsync(cnx, tx, $"UPDATE {b}.DRTPRE SET RREPR = ? WHERE UID = ? AND RSOC = ?", ct,
                        x.Representant, utilisateur, soc),
                    ChangementDroits.ServiceRenomme x => await ExecuterAsync(cnx, tx, $"UPDATE {b}.DRTSRV SET SNOM = ? WHERE SID = ?", ct, Tronquer(x.Nom, 60), serviceRegle),
                    ChangementDroits.LimiteChangee x => await ExecuterAsync(cnx, tx, $"UPDATE {b}.DRTSRV SET SLIMIT = ? WHERE SID = ?", ct,
                        x.MembresLimites ? "O" : "N", serviceRegle),
                    ChangementDroits.DroitDonne x => await ExecuterAsync(cnx, tx, $"INSERT INTO {b}.DRTSRD (SID, DCODE, DNIV) VALUES (?, ?, ?)", ct,
                        serviceRegle, x.Droit, (int)x.Niveau),
                    ChangementDroits.DroitRetire x => await ExecuterAsync(cnx, tx, $"DELETE FROM {b}.DRTSRD WHERE SID = ? AND DCODE = ?", ct, serviceRegle, x.Droit),
                    ChangementDroits.SeuilChange x => await ExecuterAsync(cnx, tx, $"UPDATE {b}.DRTSRD SET DNIV = ? WHERE SID = ? AND DCODE = ?", ct,
                        (int)x.Niveau, serviceRegle, x.Droit),
                    _ => throw new NotSupportedException($"Changement de droits inconnu : {c.GetType().Name}."),
                };
                if (ecrites != 1) throw new RegleMetierException(MessageConcurrence);
                await ExecuterAsync(cnx, tx,
                    $"INSERT INTO {b}.DRTHIS (HAUTEUR, HACTION, HSUJET, HAVANT, HAPRES, HAUTUID, HUID, HRSOC, HSID) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)", ct,
                    Tronquer(auteur, 10), ActionModification, Tronquer(c.Sujet, 80), Tronquer(c.Avant, 4000), Tronquer(c.Apres, 4000),
                    auteurUid, utilisateur, soc, service);
            }
            await PublierDroitsResultantsAsync(cnx, tx, ct);
            await tx.CommitAsync(ct);
            cache?.Vider();
            return changements.Count;
        }
        catch (OdbcException ex) when (ex.Errors.Cast<OdbcError>().Any(e => e.SQLState is "23505" or "23503" || e.NativeError is -803 or -530))
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw new RegleMetierException(MessageConcurrence);
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    // ------------------------------------------------------------------
    // Droits résultants publiés (DRTRES) : pour chaque utilisateur actif et chacune de ses sociétés, ceux des droits du
    // serveur MCP (DroitsMcp.Publies) qu'il a. Le serveur PHP lit cette table et ne calcule rien : la règle n'est écrite
    // qu'ici (SourceDroitsNouvelle). Recalculée dans la transaction de chaque écriture, sur le modèle tel qu'il va être
    // validé ; seules les lignes qui changent sont écrites. Une présence retirée emporte ses lignes (ON DELETE CASCADE).
    // En position « Ancien » de Droits:Modele, la table est tenue vide. En position « Nouveau », une première publication
    // est faite au démarrage (ValidationReglagesDroits) : sans écriture d'administration, la table resterait vide.
    // ------------------------------------------------------------------
    private async Task<int> PublierDroitsResultantsAsync(OdbcConnection cnx, OdbcTransaction tx, CancellationToken ct)
    {
        var b = Bib;
        // Tant que l'interrupteur est sur « Ancien », les réglages préparent la bascule et ne s'appliquent pas : rien n'est
        // publié (la table est tenue vide), sinon un droit MCP réglé à l'écran prendrait effet avant la bascule
        IReadOnlySet<(int, int, string)> attendus = PositionNouveau
            ? new SourceDroitsNouvelle(await LireAsync(cnx, tx, ct)).Resultants(DroitsMcp.Publies)
            : new HashSet<(int, int, string)>();
        var actuels = (await ListeAsync(cnx, tx, $"SELECT UID, RSOC, DCODE FROM {b}.DRTRES",
            rd => (rd.Entier(0), rd.Entier(1), rd.Texte(2)), ct)).ToHashSet();
        foreach (var (utilisateur, societe, droit) in actuels.Where(l => !attendus.Contains(l)))
            await ExecuterAsync(cnx, tx, $"DELETE FROM {b}.DRTRES WHERE UID = ? AND RSOC = ? AND DCODE = ?", ct, utilisateur, societe, droit);
        foreach (var (utilisateur, societe, droit) in attendus.Where(l => !actuels.Contains(l)))
            await ExecuterAsync(cnx, tx, $"INSERT INTO {b}.DRTRES (UID, RSOC, DCODE) VALUES (?, ?, ?)", ct, utilisateur, societe, droit);
        return actuels.Count(l => !attendus.Contains(l)) + attendus.Count(l => !actuels.Contains(l));
    }

    // Publication seule, sans autre écriture (démarrage en position « Nouveau ») : nombre de lignes de DRTRES changées.
    // Prend le verrou d'administration, comme toute écriture ; avant toute reprise, il n'y a rien à publier.
    public async Task<int> PublierAsync(CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = cnx.BeginTransaction();
        try
        {
            await ExecuterAsync(cnx, tx, $"UPDATE {Bib}.DRTSRV SET SLIMIT = SLIMIT", ct);   // même verrou que VerrouillerAdministrationAsync
            var changees = await PublierDroitsResultantsAsync(cnx, tx, ct);
            await tx.CommitAsync(ct);
            return changees;
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    // Lecture de la table publiée (tests, contrôle)
    public async Task<IReadOnlySet<(int Utilisateur, int Societe, string Droit)>> LireDroitsResultantsAsync(CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        return (await ListeAsync(cnx, null, $"SELECT UID, RSOC, DCODE FROM {Bib}.DRTRES", rd => (rd.Entier(0), rd.Entier(1), rd.Texte(2)), ct)).ToHashSet();
    }

    public const string MessageSansReprise = "La reprise de l'ancien système n'a pas encore été faite sur cette base : les droits ne se modifient qu'après elle.";

    // Verrou des écritures d'administration, et refus tant que la reprise n'a pas eu lieu
    private async Task VerrouillerAdministrationAsync(OdbcConnection cnx, OdbcTransaction tx, CancellationToken ct)
    {
        await ExecuterAsync(cnx, tx, $"UPDATE {Bib}.DRTSRV SET SLIMIT = SLIMIT", ct);
        await using var cmd = Commande(cnx, tx, $"SELECT COUNT(*) FROM {Bib}.DRTHIS WHERE HACTION = ?", ActionReprise);
        // Position « Nouveau » sans reprise : une nouvelle installation, que le super-administrateur remplit depuis les écrans
        if (!PositionNouveau && Convert.ToInt32(await cmd.ExecuteScalarAsync(ct)) == 0) throw new RegleMetierException(MessageSansReprise);
    }

    private async Task RefuserSiAdministreAsync(OdbcConnection cnx, OdbcTransaction tx, CancellationToken ct)
    {
        if (await AdministreDepuisAsync(cnx, tx, ct) is { } depuis)
            throw new RegleMetierException($"La reprise ne se rejoue plus : les droits sont administrés dans NetPrint depuis le {depuis:dd/MM/yyyy}.");
    }

    private static async Task<Dictionary<string, int>> OriginesAsync(OdbcConnection cnx, OdbcTransaction tx, string sql, CancellationToken ct) =>
        (await ListeAsync(cnx, tx, sql, rd => (Origine: rd.Texte(0), Id: rd.Entier(1)), ct, OrigineReprise)).ToDictionary(x => x.Origine, x => x.Id, StringComparer.Ordinal);

    private static string Tronquer(string texte, int longueur) => texte.Length <= longueur ? texte : texte[..longueur];
}

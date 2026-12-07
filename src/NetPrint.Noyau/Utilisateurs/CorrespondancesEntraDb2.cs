using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Socle.Donnees;

namespace NetPrint.Noyau.Utilisateurs;

// Tables PRTENTT, PRTENTU, PRTENTH (script db/db2/20261207-1900_PRTENT_connexion_entra.sql), journalisées.
// Chaque écriture et sa ligne d'historique PRTENTH partent dans la même transaction. GUID stockés en minuscules.
internal sealed class CorrespondancesEntraDb2(IConfiguration config) : ICorrespondancesEntra
{
    private const string DoublonSql = "23505";   // SQLSTATE DB2 ; via ODBC il arrive en 23000 avec le code natif -803 (SQL0803)
    private const string MessageDoublon = "Cet utilisateur a déjà un profil pour cette société.";
    private const string Colonnes = "ETID, EOID, RSOC, RPRF, ENOMU, ECREE, ECREEP, EUTIL";

    private string Bib => BaseDb2.Bibliotheque(config);

    private static string Guid(string s) => s.Trim().ToLowerInvariant();
    private static string Profil(string s) => s.Trim().ToUpperInvariant();
    private static string Auteur(string s) => Profil(s) is { Length: > 10 } a ? a[..10] : Profil(s);

    public async Task<OrganisationEntra?> OrganisationAsync(string tenant, CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await LireOrganisationAsync(cnx, null, tenant, ct);
    }

    public async Task<IReadOnlyList<OrganisationEntra>> OrganisationsAsync(CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"SELECT ETID, ENOM, EACTIF FROM {Bib}.PRTENTT ORDER BY ENOM, ETID";
        var liste = new List<OrganisationEntra>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct)) liste.Add(new(rd.Texte(0), rd.Texte(1), rd.Texte(2) == "O"));
        return liste;
    }

    public async Task EnregistrerOrganisationAsync(OrganisationEntra o, string auteur, CancellationToken ct = default)
    {
        var tenant = Guid(o.Tenant);
        var nom = o.Nom.Trim();
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = cnx.BeginTransaction();
        try
        {
            var avant = await LireOrganisationAsync(cnx, tx, tenant, ct);
            await using (var cmd = Commande(cnx, tx,
                avant is null
                    ? $"INSERT INTO {Bib}.PRTENTT (ENOM, EACTIF, ETID) VALUES (?, ?, ?)"
                    : $"UPDATE {Bib}.PRTENTT SET ENOM = ?, EACTIF = ? WHERE ETID = ?"))
            {
                cmd.Parameters.Valeur(nom);
                cmd.Parameters.Valeur(o.Active ? "O" : "N");
                cmd.Parameters.Valeur(tenant);
                await cmd.ExecuteNonQueryAsync(ct);
            }
            await EcrireHistoriqueAsync(cnx, tx, auteur, "O",
                avant is null ? "" : TexteOrganisation(avant with { Tenant = tenant }),
                TexteOrganisation(new OrganisationEntra(tenant, nom, o.Active)), ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<IReadOnlyList<CorrespondanceEntra>> LignesAsync(string tenant, string objet, CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"SELECT {Colonnes} FROM {Bib}.PRTENTU WHERE ETID = ? AND EOID = ? ORDER BY RSOC";
        cmd.Parameters.Valeur(Guid(tenant));
        cmd.Parameters.Valeur(Guid(objet));
        return await LireLignesAsync(cmd, ct);
    }

    public async Task<IReadOnlyList<CorrespondanceEntra>> RechercherAsync(CriteresCorrespondances c, CancellationToken ct = default)
    {
        var conditions = new List<string>();
        var valeurs = new List<object>();
        if (!string.IsNullOrWhiteSpace(c.Tenant)) { conditions.Add("ETID = ?"); valeurs.Add(Guid(c.Tenant)); }
        if (!string.IsNullOrWhiteSpace(c.Profil)) { conditions.Add(@"RPRF LIKE ? ESCAPE '\'"); valeurs.Add(Contient(Profil(c.Profil))); }
        if (!string.IsNullOrWhiteSpace(c.Nom)) { conditions.Add(@"UPPER(ENOMU) LIKE ? ESCAPE '\'"); valeurs.Add(Contient(c.Nom.Trim().ToUpperInvariant())); }
        if (c.Societe is { } s) { conditions.Add("RSOC = ?"); valeurs.Add(s); }

        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"SELECT {Colonnes} FROM {Bib}.PRTENTU"
            + (conditions.Count > 0 ? " WHERE " + string.Join(" AND ", conditions) : "")
            + " ORDER BY ENOMU, EOID, RSOC FETCH FIRST 10001 ROWS ONLY";
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return await LireLignesAsync(cmd, ct);
    }

    public async Task<string?> AjouterAsync(CorrespondanceEntra c, string auteur, CancellationToken ct = default)
    {
        var ligne = c with { Tenant = Guid(c.Tenant), Objet = Guid(c.Objet), Profil = Profil(c.Profil), NomUtilisateur = c.NomUtilisateur.Trim() };
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = cnx.BeginTransaction();
        try
        {
            await using (var cmd = Commande(cnx, tx,
                $"INSERT INTO {Bib}.PRTENTU (ETID, EOID, RSOC, RPRF, ENOMU, ECREEP) VALUES (?, ?, ?, ?, ?, ?)"))
            {
                cmd.Parameters.Valeur(ligne.Tenant);
                cmd.Parameters.Valeur(ligne.Objet);
                cmd.Parameters.Valeur(ligne.Societe);
                cmd.Parameters.Valeur(ligne.Profil);
                cmd.Parameters.Valeur(ligne.NomUtilisateur);
                cmd.Parameters.Valeur(Auteur(auteur));
                await cmd.ExecuteNonQueryAsync(ct);
            }
            await EcrireHistoriqueAsync(cnx, tx, auteur, "A", "", TexteLigne(ligne), ct);
            await tx.CommitAsync(ct);
            return null;
        }
        catch (OdbcException ex) when (EstDoublon(ex))
        {
            await tx.RollbackAsync(CancellationToken.None);
            return MessageDoublon;
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<string?> ModifierAsync(CorrespondanceEntra avant, int societe, string profil, string auteur, CancellationToken ct = default)
    {
        var demandee = avant with { Tenant = Guid(avant.Tenant), Objet = Guid(avant.Objet) };
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = cnx.BeginTransaction();
        try
        {
            // « Avant » de l'historique : la ligne telle qu'elle est en base, pas celle de l'écran (peut-être périmée)
            if (await LireLigneAsync(cnx, tx, demandee.Tenant, demandee.Objet, demandee.Societe, ct) is not { } ancienne)
            {
                await tx.RollbackAsync(CancellationToken.None);
                return "Cette correspondance n'existe plus : actualisez la liste.";
            }
            var nouvelle = ancienne with { Societe = societe, Profil = Profil(profil) };
            await using (var cmd = Commande(cnx, tx,
                $"UPDATE {Bib}.PRTENTU SET RSOC = ?, RPRF = ? WHERE ETID = ? AND EOID = ? AND RSOC = ?"))
            {
                cmd.Parameters.Valeur(nouvelle.Societe);
                cmd.Parameters.Valeur(nouvelle.Profil);
                cmd.Parameters.Valeur(ancienne.Tenant);
                cmd.Parameters.Valeur(ancienne.Objet);
                cmd.Parameters.Valeur(ancienne.Societe);
                if (await cmd.ExecuteNonQueryAsync(ct) == 0)
                {
                    await tx.RollbackAsync(CancellationToken.None);
                    return "Cette correspondance n'existe plus : actualisez la liste.";
                }
            }
            await EcrireHistoriqueAsync(cnx, tx, auteur, "M", TexteLigne(ancienne), TexteLigne(nouvelle), ct);
            await tx.CommitAsync(ct);
            return null;
        }
        catch (OdbcException ex) when (EstDoublon(ex))
        {
            await tx.RollbackAsync(CancellationToken.None);
            return MessageDoublon;
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task SupprimerAsync(CorrespondanceEntra c, string auteur, CancellationToken ct = default)
    {
        var demandee = c with { Tenant = Guid(c.Tenant), Objet = Guid(c.Objet) };
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = cnx.BeginTransaction();
        try
        {
            // « Avant » de l'historique : la ligne telle qu'elle est en base ; déjà supprimée, rien à faire
            if (await LireLigneAsync(cnx, tx, demandee.Tenant, demandee.Objet, demandee.Societe, ct) is not { } ligne)
            {
                await tx.RollbackAsync(CancellationToken.None);
                return;
            }
            int n;
            await using (var cmd = Commande(cnx, tx, $"DELETE FROM {Bib}.PRTENTU WHERE ETID = ? AND EOID = ? AND RSOC = ?"))
            {
                cmd.Parameters.Valeur(ligne.Tenant);
                cmd.Parameters.Valeur(ligne.Objet);
                cmd.Parameters.Valeur(ligne.Societe);
                n = await cmd.ExecuteNonQueryAsync(ct);
            }
            if (n > 0) await EcrireHistoriqueAsync(cnx, tx, auteur, "S", TexteLigne(ligne), "", ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task MarquerUtilisationAsync(string tenant, string objet, int societe, CancellationToken ct = default)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"UPDATE {Bib}.PRTENTU SET EUTIL = CURRENT TIMESTAMP WHERE ETID = ? AND EOID = ? AND RSOC = ?";
        cmd.Parameters.Valeur(Guid(tenant));
        cmd.Parameters.Valeur(Guid(objet));
        cmd.Parameters.Valeur(societe);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // ---------- Aides ----------

    // Motif LIKE « contient » : la saisie est prise telle quelle, ses « % » et « _ » ne sont pas des jokers (ESCAPE '\')
    internal static string Contient(string saisie) =>
        "%" + saisie.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";

    // Identification (organisation, utilisateur) puis « société;profil » ; 400 caractères au plus (HAVANT, HAPRES)
    private static string TexteLigne(CorrespondanceEntra c) => $"{c.Tenant} {c.Objet} : {c.Societe};{c.Profil}";

    // Identification (organisation) puis « nom;actif »
    private static string TexteOrganisation(OrganisationEntra o) => $"{o.Tenant} : {o.Nom};{(o.Active ? "O" : "N")}";

    private static bool EstDoublon(OdbcException ex) => ex.Errors.Cast<OdbcError>().Any(e => e.SQLState == DoublonSql || e.NativeError == -803);

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        try { await cnx.OuvrirAsync(ct); }
        catch { await cnx.DisposeAsync(); throw; }
        return cnx;
    }

    private static OdbcCommand Commande(OdbcConnection cnx, OdbcTransaction? tx, string sql)
    {
        var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        return cmd;
    }

    private async Task<OrganisationEntra?> LireOrganisationAsync(OdbcConnection cnx, OdbcTransaction? tx, string tenant, CancellationToken ct)
    {
        await using var cmd = Commande(cnx, tx, $"SELECT ETID, ENOM, EACTIF FROM {Bib}.PRTENTT WHERE ETID = ?");
        cmd.Parameters.Valeur(Guid(tenant));
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        return await rd.ReadAsync(ct) ? new OrganisationEntra(rd.Texte(0), rd.Texte(1), rd.Texte(2) == "O") : null;
    }

    // Ligne actuelle (organisation, utilisateur, société), lue dans la transaction de l'écriture ; null si elle n'existe plus.
    // Le lecteur est fermé avant l'écriture qui suit.
    private async Task<CorrespondanceEntra?> LireLigneAsync(OdbcConnection cnx, OdbcTransaction tx, string tenant, string objet,
        int societe, CancellationToken ct)
    {
        await using var cmd = Commande(cnx, tx, $"SELECT {Colonnes} FROM {Bib}.PRTENTU WHERE ETID = ? AND EOID = ? AND RSOC = ?");
        cmd.Parameters.Valeur(tenant);
        cmd.Parameters.Valeur(objet);
        cmd.Parameters.Valeur(societe);
        var lignes = await LireLignesAsync(cmd, ct);
        return lignes.Count > 0 ? lignes[0] : null;
    }

    private static async Task<IReadOnlyList<CorrespondanceEntra>> LireLignesAsync(OdbcCommand cmd, CancellationToken ct)
    {
        var liste = new List<CorrespondanceEntra>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
            liste.Add(new(rd.Texte(0), rd.Texte(1), rd.Entier(2), rd.Texte(3), rd.Texte(4),
                rd.GetDateTime(5), rd.Texte(6), rd.IsDBNull(7) ? null : rd.GetDateTime(7)));
        return liste;
    }

    private async Task EcrireHistoriqueAsync(OdbcConnection cnx, OdbcTransaction tx, string auteur, string action,
        string avant, string apres, CancellationToken ct)
    {
        await using var cmd = Commande(cnx, tx,
            $"INSERT INTO {Bib}.PRTENTH (HPROF, HACTION, HAVANT, HAPRES) VALUES (?, ?, ?, ?)");
        cmd.Parameters.Valeur(Auteur(auteur));
        cmd.Parameters.Valeur(action);
        cmd.Parameters.Valeur(avant.Length > 400 ? avant[..400] : avant);
        cmd.Parameters.Valeur(apres.Length > 400 ? apres[..400] : apres);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
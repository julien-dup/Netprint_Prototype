using System.Data;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Création d'un dossier sans source (DOS500 origine à blanc, R13), en une transaction :
//   1. client existant (et du représentant imposé), catégorie connue (AA0009) ; n° et clé (GETDOSSIER natif de l'enseigne et de la
//      catégorie) ; détail déjà présent sous ce n° refusé ;
//   2. en-tête : client, type, catégorie, désignation, quantité, modèle nouveau (compteur NK), saisi le jour même, compteur de
//      dossiers du client (IC) ; BAT, maquette, BAT machine, modification de compo = N, « avec devis » = O, éditions DOS005 ;
//      zones du client ; date de livraison / mise à disposition (CreationDossierDb2.DateAsync) ;
//   3. marqueurs Direct Planning, journal NEG100E « C », audit EVE200 « CR ». Pas de détail technique : il se saisit ensuite.
// =====================================================================
internal sealed class CreationDossierViergeDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    public async Task<NumeroOf> CreerAsync(int societe, string profil, CreationVierge c, int? representant, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var valide = false;
        try
        {
            var cree = await CreerDansAsync(cnx, tx, Bib, NumerotationDossiersDb2.CleCalculee(config, societe), societe, profil, c, DateTime.Now, ct, representant);
            await tx.CommitAsync(ct);
            valide = true;
            return cree;
        }
        finally
        {
            if (!valide) await tx.RollbackAsync(CancellationToken.None);
        }
    }

    internal static async Task<NumeroOf> CreerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, bool cleCalculee, int societe, string profil,
        CreationVierge c, DateTime maintenant, CancellationToken ct, int? representant = null)
    {
        async Task<string?> Texte(string sql, params object?[] valeurs)
        {
            await using var rd = await Db2Production.Lire(cnx, tx, sql, ct, valeurs);
            return await rd.ReadAsync(ct) ? rd.Texte(0) : null;
        }
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT CREPRE FROM {b}.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?", ct,
                         societe, c.CompteGeneral, c.CompteClient))
        {
            if (!await rd.ReadAsync(ct)) throw new RegleMetierException($"Le client {c.CompteGeneral} {c.CompteClient} n'existe pas.");
            if (representant is { } rep && rd.Entier(0) != rep)
                throw new RegleMetierException($"Le client {c.CompteGeneral} {c.CompteClient} n'est pas de votre secteur (représentant {rd.Entier(0)}).");
        }
        if (await Texte($"SELECT 'O' FROM {b}.AA0009 WHERE RSOC = ? AND RCAT = ?", societe, c.Categorie) is null)
            throw new RegleMetierException($"La catégorie {c.Categorie} n'existe pas.");

        var cree = await NumerotationDossiersDb2.AttribuerAsync(cnx, tx, b, societe, c.Enseigne, c.Categorie, c.CompteGeneral, c.CompteClient,
            cleCalculee, ct);
        if (await RecopieDevisDb2.DetailExistantAsync(cnx, tx, b, societe, cree.Numero, cree.Cle, ct) is { } reste)
            throw new RegleMetierException($"Le n° attribué {cree.Libelle} a déjà du détail technique ({reste}, reste d'un ancien dossier) : "
                + "création refusée, à vérifier.");
        var compteur = await Db2Production.CompteurSuivantAsync(cnx, tx, b, societe, "IC", OuvertureOfDb2.Argument(c.Enseigne, c.CompteClient), ct);
        var modele = await Db2Production.CompteurSuivantAsync(cnx, tx, b, societe, "NK", " ", ct);
        string edition = "N", editionQuantite = "N";
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT PDEDTD, PDEDIQ FROM {b}.DOS005 WHERE RSOC = ?", ct, societe))
            if (await rd.ReadAsync(ct)) (edition, editionQuantite) = (rd.Texte(0) == "" ? "N" : rd.Texte(0), rd.Texte(1) == "" ? "N" : rd.Texte(1));

        var valeurs = new List<(string Colonne, object? Valeur)>
        {
            ("RSOC", societe), ("RDOSS", cree.Numero), ("CCDCLE", cree.Cle), ("RGEN", c.CompteGeneral), ("RCLI", c.CompteClient),
            ("CCENSE", c.Enseigne), ("CCAT", c.Categorie), ("CCSCAT", c.SousCategorie),
            ("CCDES1", c.Designation1), ("CCDES2", c.Designation2), ("CCQTEC", c.Quantite),
            ("CCTYPC", c.Type == TypeDossier.Of ? "2" : "1"), ("CCMODL", modele), ("CCINDC", "A"),
            ("CCDATA", maintenant.Year), ("CCDATM", maintenant.Month), ("CCDATJ", maintenant.Day), ("CCEDIT", edition), ("CCEDIQ", editionQuantite),
            ("CCBAT", "N"), ("CCMAQ", "N"), ("CCOPT9", "N"), ("CCMODC", "N"), ("CCADEV", "O"), ("CCPROF", profil.ToUpperInvariant()), ("CCCPTC", compteur),
        };
        await using (var cmd = Db2Production.Commande(cnx, tx,
                         $"INSERT INTO {b}.AB001 ({string.Join(", ", valeurs.Select(v => v.Colonne))}) VALUES ({string.Join(", ", valeurs.Select(_ => "?"))})",
                         [.. valeurs.Select(v => v.Valeur)]))
            await cmd.ExecuteNonQueryAsync(ct);
        await CreationDossierDb2.ZonesDuClientAsync(cnx, tx, b, societe, profil, cree.Numero, cree.Cle, ct);
        await CreationDossierDb2.DateAsync(cnx, tx, b, societe, cree.Numero, cree.Cle, c.Date, ct);

        var nouveau = new EnteteDossierSaisie { Numero = cree.Numero, Cle = cree.Cle, Type = c.Type, Bat = false };
        await MarqueursAgendaDb2.MarqueursAsync(cnx, tx, b, societe, nouveau, cree.Cle, maintenant, ct);
        await CreationDossierDb2.JournalCreationAsync(cnx, tx, b, societe, profil, cree.Numero, cree.Cle, maintenant, ct);
        await CreationDossierDb2.AuditAsync(cnx, tx, b, societe, profil, cree.Numero, cree.Cle, ct);
        return cree;
    }
}

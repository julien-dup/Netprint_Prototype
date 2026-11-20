using System.Data;
using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Création d'un OF d'après un devis client, sans demande du lancement en fabrication (DOS500 création, origine D ; lot P2e),
// en une transaction :
//   1. devis verrouillé, refusé s'il est déjà passé en commande, d'un autre représentant que celui imposé, ou d'un prospect ; n° et clé (GETDOSSIER de l'enseigne et de la catégorie du
//      devis, NumerotationDossiersDb2) ; détail déjà présent sous ce n° refusé ;
//   2. en-tête : client, catégorie, désignation et quantité du devis (ou la quantité donnée), modèle du devis (sinon nouveau,
//      compteur NK), saisi le jour même ; puis zones du devis (OuvertureOfDb2.EnteteDevisAsync, comme l'ouverture d'un OF),
//      zones du client, date de mise à disposition exigée (CreationDossierDb2.DateAsync) ;
//   3. détail technique du devis (RecopieDevisDb2, devis passé en commande). Pas de plan de livraison : un OF n'est pas livré
//      (production stockée, David 14/11 ; DOS500 recopiait D50001 → EXP020) ;
//   4. marqueurs Direct Planning, journal NEG100E « C », audit EVE200 « CR ». Pas d'articles (AB0020) : l'OF n'est lié à aucune
//      commande, comme dans DOS500.
// =====================================================================
internal sealed class CreationDepuisDevisDb2(IConfiguration config)
{
    private string Bib => BaseDb2.Bibliotheque(config);

    // Enseignes de la société (AA0007.SOP03 = O : PRT320F) ; null si elle n'en gère pas
    public async Task<IReadOnlyList<(string Code, string Nom)>?> EnseignesAsync(int societe, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using (var rd = await Db2Production.Lire(cnx, null, $"SELECT SOP03 FROM {Bib}.AA0007 WHERE RSOC = ?", ct, societe))
            if (!await rd.ReadAsync(ct) || rd.Texte(0) != "O") return null;
        var liste = new List<(string, string)>();
        await using (var rd = await Db2Production.Lire(cnx, null,
                         $"SELECT RENSEI, ENRS FROM {Bib}.PRT320F WHERE RSOC = ? AND ENTAG <> '*' ORDER BY RENSEI", ct, societe))
            while (await rd.ReadAsync(ct)) liste.Add((rd.Texte(0), rd.Texte(1)));
        return liste;
    }

    public async Task<NumeroOf> CreerAsync(int societe, string profil, DevisSource devis, string enseigne, long? quantite, DateOnly date,
        int? representant, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var valide = false;
        try
        {
            var cree = await CreerDansAsync(cnx, tx, Bib, NumerotationDossiersDb2.CleCalculee(config, societe), societe, profil, devis, enseigne, quantite,
                date, DateTime.Now, ct, representant);
            await tx.CommitAsync(ct);
            valide = true;
            return cree;
        }
        finally
        {
            if (!valide) await tx.RollbackAsync(CancellationToken.None);
        }
    }

    // Création dans une transaction fournie (les tests l'annulent ensuite)
    internal static async Task<NumeroOf> CreerDansAsync(OdbcConnection cnx, OdbcTransaction tx, string b, bool cleCalculee, int societe,
        string profil, DevisSource devis, string enseigne, long? quantite, DateOnly date, DateTime maintenant, CancellationToken ct,
        int? representant = null)
    {
        int compteGeneral, compteClient, modele;
        string categorie, sousCategorie, designation1, designation2;
        long quantiteDevis;
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT d.RGEN, d.RCLI, d.DECAT, d.DESCAT, d.DEDES1, d.DEDES2, d.DEQTED, d.DEMODP, d.DETAG, d.DEREPR,
                   (SELECT COUNT(*) FROM {b}.AA0003 c WHERE c.RSOC = d.RSOC AND c.RGEN = d.RGEN AND c.RCLI = d.RCLI)
            FROM {b}.D5000F d
            WHERE d.RSOC = ? AND d.RCOUT = 'C' AND d.RDEV = ? AND d.RVERS = ? AND d.RHYPO = ?
            WITH RS USE AND KEEP EXCLUSIVE LOCKS
            """, ct, societe, devis.Numero, devis.Version, devis.Hypothese))
        {
            if (!await rd.ReadAsync(ct)) throw new RegleMetierException($"Le {devis.Libelle} n'existe pas.");
            if (rd.Texte(8) == "*") throw new RegleMetierException($"Le {devis.Libelle} est déjà passé en commande.");
            if (representant is { } rep && rd.Entier(9) != rep)
                throw new RegleMetierException($"Le {devis.Libelle} n'est pas de votre secteur (représentant {rd.Entier(9)}).");
            if (rd.Entier(10) == 0)
                throw new RegleMetierException($"Le client du {devis.Libelle} ({rd.Entier(0)} {rd.Entier(1)}) n'existe pas : un prospect ne peut pas avoir d'OF.");
            (compteGeneral, compteClient, categorie, sousCategorie, designation1, designation2, quantiteDevis, modele) =
                (rd.Entier(0), rd.Entier(1), rd.Texte(2), rd.Texte(3), rd.Texte(4), rd.Texte(5), (long)rd.Nombre(6), rd.Entier(7));
        }

        var cree = await NumerotationDossiersDb2.AttribuerAsync(cnx, tx, b, societe, enseigne, categorie, compteGeneral, compteClient, cleCalculee, ct);
        if (await RecopieDevisDb2.DetailExistantAsync(cnx, tx, b, societe, cree.Numero, cree.Cle, ct) is { } reste)
            throw new RegleMetierException($"Le n° attribué {cree.Libelle} a déjà du détail technique ({reste}, reste d'un ancien dossier) : "
                + "création refusée, à vérifier.");
        var compteur = await Db2Production.CompteurSuivantAsync(cnx, tx, b, societe, "IC", OuvertureOfDb2.Argument(enseigne, compteClient), ct);
        if (modele == 0) modele = await Db2Production.CompteurSuivantAsync(cnx, tx, b, societe, "NK", " ", ct);
        string edition = " ", editionQuantite = " ", sop13 = "";
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT PDEDTD, PDEDIQ FROM {b}.DOS005 WHERE RSOC = ?", ct, societe))
            if (await rd.ReadAsync(ct)) (edition, editionQuantite) = (rd.Texte(0) == "" ? " " : rd.Texte(0), rd.Texte(1) == "" ? " " : rd.Texte(1));
        await using (var rd = await Db2Production.Lire(cnx, tx, $"SELECT SOP13 FROM {b}.AA0007 WHERE RSOC = ?", ct, societe))
            if (await rd.ReadAsync(ct)) sop13 = rd.Texte(0);

        // En-tête minimal (les autres zones à leur valeur par défaut), puis zones du devis et du client, et la date
        var valeurs = new List<(string Colonne, object? Valeur)>
        {
            ("RSOC", societe), ("RDOSS", cree.Numero), ("CCDCLE", cree.Cle), ("RGEN", compteGeneral), ("RCLI", compteClient),
            ("CCENSE", enseigne == "" ? " " : enseigne), ("CCAT", categorie == "" ? " " : categorie), ("CCSCAT", sousCategorie == "" ? " " : sousCategorie),
            ("CCDES1", designation1 == "" ? " " : designation1), ("CCDES2", designation2 == "" ? " " : designation2),
            ("CCQTEC", quantite ?? quantiteDevis), ("CCTYPC", "2"), ("CCMODL", modele), ("CCINDC", "A"),
            ("CCDATA", maintenant.Year), ("CCDATM", maintenant.Month), ("CCDATJ", maintenant.Day), ("CCEDIT", edition), ("CCEDIQ", editionQuantite),
        };
        await using (var cmd = Db2Production.Commande(cnx, tx,
                         $"INSERT INTO {b}.AB001 ({string.Join(", ", valeurs.Select(v => v.Colonne))}) VALUES ({string.Join(", ", valeurs.Select(_ => "?"))})",
                         [.. valeurs.Select(v => v.Valeur)]))
            await cmd.ExecuteNonQueryAsync(ct);
        await OuvertureOfDb2.EnteteDevisAsync(cnx, tx, b, societe, cree.Numero, cree.Cle, profil, devis, bag: false, compteur, sop13, ct);
        await CreationDossierDb2.ZonesDuClientAsync(cnx, tx, b, societe, profil, cree.Numero, cree.Cle, ct);
        await CreationDossierDb2.DateAsync(cnx, tx, b, societe, cree.Numero, cree.Cle, date, ct);

        // Détail technique du devis
        var d = new RecopieDevisDb2.Devis(devis.Numero, devis.Version, devis.Hypothese);
        await RecopieDevisDb2.RecopierAsync(cnx, tx, b, societe, cree.Numero, cree.Cle, categorie, d, ct);
        // Autre quantité que celle du devis : éléments recalculés pour elle (SPRECE), comme DOS500 à la validation
        if (quantite is { } q && q != quantiteDevis)
            await RecalculElementsDb2.RecalculerAsync(cnx, tx, b, societe, cree.Numero, cree.Cle, ct);

        var nouveau = new EnteteDossierSaisie { Numero = cree.Numero, Cle = cree.Cle, Type = TypeDossier.Of, Bat = false };
        await MarqueursAgendaDb2.MarqueursAsync(cnx, tx, b, societe, nouveau, cree.Cle, maintenant, ct);
        await CreationDossierDb2.JournalCreationAsync(cnx, tx, b, societe, profil, cree.Numero, cree.Cle, maintenant, ct);
        await CreationDossierDb2.AuditAsync(cnx, tx, b, societe, profil, cree.Numero, cree.Cle, ct);
        return cree;
    }

    private async Task<OdbcConnection> OuvrirAsync(CancellationToken ct)
    {
        var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        return cnx;
    }
}

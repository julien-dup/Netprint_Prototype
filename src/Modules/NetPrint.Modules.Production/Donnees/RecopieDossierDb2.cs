using System.Collections.Concurrent;
using System.Data.Common;
using System.Data.Odbc;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Recopie du détail technique du dossier précédent dans un OF ouvert, dans la transaction de l'ouverture (DOS500 SPValDos, création depuis un dossier temporaire
// avec dossier précédent ou dernier dossier du modèle, indicateur 24 ; lot P2c). Lignes recopiées telles quelles, n° et clé
// changés, sauf :
//   - éléments AB003 : réservation et commande du papier remises à zéro (F3WRES / F3WCDE à N) ; coloris AB0031, plaques
//     AB003B et outils AB003C recopiés ;
//   - matières AB002 : à réserver (F2WRES = O), réservation remise à zéro ;
//   - charge machine AB008 : semaine du nouveau dossier, semaine de planification et ordre à zéro ;
//   - plan de livraison EXP020 : un seul lieu facturé (CCNBLV = 1, CCLFAC = F) → une ligne à l'adresse du client du nouveau
//     dossier (AA0003), avec la date de livraison (sinon la semaine) ; sinon toutes les lignes (dates et quantités du dossier
//     précédent, comme le RPG), sauf si le client a changé (indicateur 42 de DOS500) ; quantité livrée et solde à zéro.
//     ÉCART : la ligne d'un seul lieu prend la quantité de l'OF et n'a pas de n° d'adresse (le RPG gardait ceux de l'ancienne ligne).
// Recopiés aussi : texte technique AB0011, données variables AB0071, texte libre AB0014, cortège AB0015, sous-traitances AB006.
// Pas recopiés (comme le RPG pour l'indicateur 24) : constantes de fabrication AB007, informations d'étiquettes ABETI ; le
// dossier précédent n'est pas marqué « renouvelé » (CCTAGR) ; les compléments de facturation AB004 ne le sont plus depuis 2010.
// =====================================================================
internal static class RecopieDossierDb2
{
    internal sealed record Dossier(int Numero, string Cle);

    // Recopie complète, après l'écriture de l'en-tête du nouveau dossier (le plan de livraison le lit)
    public static async Task RecopierAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, Dossier precedent, Dossier cible, int semaine,
        int anneeSemaine, CancellationToken ct)
    {
        await RecopierDetailAsync(cnx, tx, b, societe, precedent, cible, semaine, anneeSemaine, ct);
        await RecopierLivraisonAsync(cnx, tx, b, societe, precedent, cible, ct);
    }

    // Données variables, textes, éléments, matières, sous-traitances, charge machine
    private static async Task RecopierDetailAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, Dossier precedent, Dossier cible, int semaine,
        int anneeSemaine, CancellationToken ct)
    {
        await CopierAsync(cnx, tx, b, "AB0071", "F7DCLE", societe, precedent, cible, [], ct);
        await CopierAsync(cnx, tx, b, "AB0014", "F14CLE", societe, precedent, cible, [], ct);
        await CopierAsync(cnx, tx, b, "AB0015", "F15CLE", societe, precedent, cible, [], ct);
        await CopierAsync(cnx, tx, b, "AB003", "F3DCLE", societe, precedent, cible, new()
        {
            ["F3WRES"] = "N", ["F3WCDE"] = "N", ["F3RES"] = 0, ["F3AARE"] = 0, ["F3MMRE"] = 0, ["F3JJRE"] = 0,
            ["F3CDE"] = 0, ["F3AACD"] = 0, ["F3MMCD"] = 0, ["F3JJCD"] = 0,
        }, ct);
        await CopierAsync(cnx, tx, b, "AB0031", "F3DCLE", societe, precedent, cible, [], ct);
        await CopierAsync(cnx, tx, b, "AB003B", "F3DCLE", societe, precedent, cible, [], ct);
        await CopierAsync(cnx, tx, b, "AB003C", "F3DCLE", societe, precedent, cible, [], ct);
        await CopierAsync(cnx, tx, b, "AB002", "F2DCLE", societe, precedent, cible, new()
        {
            ["F2WRES"] = "O", ["F2RES"] = 0, ["F2AARE"] = 0, ["F2MMRE"] = 0, ["F2JJRE"] = 0,
        }, ct);
        await CopierAsync(cnx, tx, b, "AB006", "F6DCLE", societe, precedent, cible, [], ct);
        await CopierAsync(cnx, tx, b, "AB008", "F8DCLE", societe, precedent, cible, new()
        {
            ["F8SCSS"] = semaine, ["F8SCAA"] = anneeSemaine, ["F8SPSS"] = 0, ["F8SPAA"] = 0, ["F8ORD"] = 0,
        }, ct);
    }

    // Texte technique, plan de livraison (lit l'en-tête du nouveau dossier)
    private static async Task RecopierLivraisonAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, Dossier precedent,
        Dossier cible, CancellationToken ct)
    {
        await CopierAsync(cnx, tx, b, "AB0011", "CCDCLE", societe, precedent, cible, [], ct);

        int lieux = 0, compteGeneral = 0, compteClient = 0, anneeLivraison = 0, moisLivraison = 0, jourLivraison = 0, semaine = 0, anneeSemaine = 0;
        decimal quantite = 0;
        var memeClient = false;
        string facturation = "";
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT p.CCNBLV, p.CCLFAC, n.RGEN, n.RCLI, n.CCDTLA, n.CCDTLM, n.CCDTLJ, n.CCDTSS, n.CCDTSA, n.CCQTEC,
                   CASE WHEN p.RGEN = n.RGEN AND p.RCLI = n.RCLI THEN 1 ELSE 0 END
            FROM {b}.AB001 p, {b}.AB001 n
            WHERE p.RSOC = ? AND p.RDOSS = ? AND p.CCDCLE = ? AND n.RSOC = p.RSOC AND n.RDOSS = ? AND n.CCDCLE = ?
            """, ct, societe, precedent.Numero, precedent.Cle, cible.Numero, cible.Cle))
            if (await rd.ReadAsync(ct))
            {
                (lieux, facturation, compteGeneral, compteClient, anneeLivraison, moisLivraison, jourLivraison, semaine, anneeSemaine) =
                    (rd.Entier(0), rd.Texte(1), rd.Entier(2), rd.Entier(3), rd.Entier(4), rd.Entier(5), rd.Entier(6), rd.Entier(7), rd.Entier(8));
                (quantite, memeClient) = (rd.Nombre(9), rd.Entier(10) == 1);
            }

        Dictionary<string, object?> remisAZero = new() { ["PDQDLI"] = 0, ["PDSOLD"] = " " };
        if (lieux != 1 || facturation != "F")
        {
            if (memeClient) await CopierAsync(cnx, tx, b, "EXP020", "F4DCLE", societe, precedent, cible, remisAZero, ct);
            return;
        }

        // Un seul lieu, livré à l'adresse de facturation : première ligne du dossier précédent à l'adresse du client
        var colonnes = await ColonnesAsync(cnx, tx, b, "EXP020", ct);
        var adresse = new Dictionary<string, string>
        {
            ["RSOC"] = "c.RSOC", ["F4NLIG"] = "1", ["F4FJ"] = "c.CFJ", ["F4RS"] = "c.CNOM", ["F4RUE1"] = "c.CRUE1", ["F4RUE2"] = "c.CRUE2",
            ["F4CP"] = "c.CPOSTA", ["F4VILL"] = "c.CVILLE", ["F4OBS"] = "c.CCOMTR", ["F4TRS"] = "c.CTRANS", ["F4BART"] = "c.CODBAR",
            ["F4DEPT"] = "c.CDEPT", ["F4NADC"] = "0", ["PDQDLI"] = "0", ["PDSOLD"] = "' '",
        };
        // Valeurs passées en paramètres : n° et clé, quantité de l'OF, date de livraison (sinon semaine)
        var imposees = new Dictionary<string, object?> { ["RDOSS"] = cible.Numero, ["F4DCLE"] = cible.Cle, ["PQTE"] = quantite };
        if (anneeLivraison != 0) { imposees["PDEDAA"] = Annee(anneeLivraison); imposees["PDEDMM"] = moisLivraison; imposees["PDEDJJ"] = jourLivraison; }
        else { imposees["PDELAA"] = Annee(anneeSemaine); imposees["PDELSS"] = semaine; }
        var ordre = colonnes.Keys.ToList();
        var parametres = new List<object?>();
        var select = new List<string>();
        foreach (var c in ordre)
            if (imposees.TryGetValue(c, out var v)) { select.Add(Cast(colonnes[c])); parametres.Add(v); }
            else if (adresse.TryGetValue(c, out var e)) select.Add(e);
            else select.Add($"COALESCE(p.{c}, {Defaut(colonnes[c])})");
        parametres.AddRange([societe, precedent.Numero, precedent.Cle, societe, precedent.Numero, precedent.Cle, societe, compteGeneral, compteClient]);
        await using var cmd = Db2Production.Commande(cnx, tx, $"""
            INSERT INTO {b}.EXP020 ({string.Join(", ", ordre)})
            SELECT {string.Join(", ", select)}
            FROM {b}.AA0003 c
            LEFT OUTER JOIN {b}.EXP020 p ON p.RSOC = ? AND p.RDOSS = ? AND p.F4DCLE = ?
                 AND p.F4NLIG = (SELECT MIN(F4NLIG) FROM {b}.EXP020 WHERE RSOC = ? AND RDOSS = ? AND F4DCLE = ?)
            WHERE c.RSOC = ? AND c.RGEN = ? AND c.RCLI = ?
            """, [.. parametres]);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // Année sur deux chiffres complétée (MOVEL 20 du RPG)
    internal static int Annee(int a) => a is > 0 and < 100 ? 2000 + a : a;

    // Copie des lignes d'une table du dossier précédent vers le nouveau dossier, avec des valeurs imposées
    private static async Task CopierAsync(OdbcConnection cnx, OdbcTransaction tx, string b, string table, string colonneCle, int societe,
        Dossier precedent, Dossier cible, Dictionary<string, object?> imposees, CancellationToken ct)
    {
        var colonnes = await ColonnesAsync(cnx, tx, b, table, ct);
        var valeurs = new Dictionary<string, object?>(imposees) { ["RDOSS"] = cible.Numero, [colonneCle] = cible.Cle };
        var select = new List<string>();
        var parametres = new List<object?>();
        foreach (var (c, type) in colonnes)
            if (valeurs.TryGetValue(c, out var v)) { select.Add(Cast(type)); parametres.Add(v); }
            else select.Add(c);
        parametres.AddRange([societe, precedent.Numero, precedent.Cle]);
        await using var cmd = Db2Production.Commande(cnx, tx, $"""
            INSERT INTO {b}.{table} ({string.Join(", ", colonnes.Keys)})
            SELECT {string.Join(", ", select)} FROM {b}.{table} WHERE RSOC = ? AND RDOSS = ? AND {colonneCle} = ?
            """, [.. parametres]);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // Colonnes d'une table dans l'ordre, avec leur type SQL (lues une fois par bibliothèque et par table). Tables du détail :
    // colonnes CHAR et NUMERIC / DECIMAL seulement, sans colonne générée ; une autre colonne est refusée plutôt que mal recopiée.
    private static readonly ConcurrentDictionary<(string, string), Dictionary<string, string>> Catalogue = new();

    private static async Task<Dictionary<string, string>> ColonnesAsync(OdbcConnection cnx, OdbcTransaction tx, string b, string table, CancellationToken ct)
    {
        var bibliotheque = b.Trim().ToUpperInvariant();
        if (Catalogue.TryGetValue((bibliotheque, table), out var connues)) return connues;
        var colonnes = new Dictionary<string, string>();
        await using (DbDataReader rd = await Db2Production.Lire(cnx, tx, """
            SELECT COLUMN_NAME, DATA_TYPE, LENGTH, COALESCE(NUMERIC_SCALE, 0), IS_IDENTITY, HAS_DEFAULT FROM QSYS2.SYSCOLUMNS
            WHERE TABLE_SCHEMA = ? AND TABLE_NAME = ? ORDER BY ORDINAL_POSITION
            """, ct, bibliotheque, table))
            while (await rd.ReadAsync(ct))
            {
                var type = rd.Texte(1);
                if (type is not ("CHAR" or "NUMERIC" or "DECIMAL") || rd.Texte(4) == "YES" || rd.Texte(5) is not ("N" or "Y"))
                    throw new InvalidOperationException($"{bibliotheque}.{table}.{rd.Texte(0)} : colonne {type} non prévue par la recopie du dossier précédent.");
                colonnes[rd.Texte(0)] = type == "CHAR" ? $"CHAR({rd.Entier(2)})" : $"{type}({rd.Entier(2)}, {rd.Entier(3)})";
            }
        if (colonnes.Count == 0) throw new InvalidOperationException($"Table {bibliotheque}.{table} introuvable.");
        Catalogue[(bibliotheque, table)] = colonnes;
        return colonnes;
    }

    private static string Cast(string type) => $"CAST(? AS {type})";
    private static string Defaut(string type) => type.StartsWith("NUMERIC") || type.StartsWith("DECIMAL") ? "0" : "' '";
}

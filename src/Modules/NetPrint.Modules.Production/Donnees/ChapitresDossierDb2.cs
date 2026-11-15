using System.Data.Common;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Contenu des chapitres d'un dossier de fabrication, en lecture (lot P1) : un chapitre de DOS510 = une ou plusieurs tables
// lues telles quelles, chacune décrite par sa requête et ses colonnes typées (le format d'affichage suit le type).
// Chaque chapitre n'est lu qu'à l'ouverture de son onglet (comme FEN_OF de HistoriqueDossiers).
// Tables : EXP020 (plan de livraison, EXP040), AB003 (éléments, DOS520), AB002 + C000F (matières, DOS530), AB006 (sous-
// traitances, DOS540), AB007 (données de fabrication, DOS570), AB0011 (texte technique, DOS560), AB004 (compléments de
// facturation, DOS550), AB009 (BAG, DOS595), ARC100F (ARC, ARC100), AB0014 (texte libre, DOS596), ABREPD + AB0020
// (répartition, DOSREP), ABMAQ (maquettes, DOSMAQ), AFC020 (outillage, DOSAFC), ABDIRP (gamme Direct Planning, GammeDP2).
// =====================================================================
internal sealed class ChapitresDossierDb2(IConfiguration config)
{
    // Types de colonne : texte, entier (vide si 0), nombre décimal (vide si 0), date AAAAMMJJ, case O/N, format L × H
    // (deux colonnes SQL), poses par planche (15 colonnes SQL : « planche:poses »)
    internal enum Genre { Texte, Entier, Nombre, Date, OuiNon, Format, Poses }

    internal sealed record Colonne(string Libelle, Genre Genre = Genre.Texte)
    {
        public int Largeur => Genre switch { Genre.Format => 2, Genre.Poses => 15, _ => 1 };
        public bool AlignerADroite => Genre is Genre.Entier or Genre.Nombre;
    }

    private sealed record Definition(string Titre, string Sql, Colonne[] Colonnes, bool Texte = false, string Vide = "Rien de saisi.");

    // Dates AAAA, MM, JJ en trois zones → AAAAMMJJ
    private static string Date3(string a, string m, string j) => $"({a} * 10000 + {m} * 100 + {j})";

    private const string Cle = "RSOC = ? AND RDOSS = ?";

    private static IReadOnlyList<Definition> Definitions(string code, string b) => code switch
    {
        "EXP040" => [new("Plan de livraison", $"""
            SELECT F4NLIG, F4RS, F4CP, F4VILL, F4PAY, PQTE, {Date3("PDEDAA", "PDEDMM", "PDEDJJ")},
                   CASE WHEN PDELSS <> 0 THEN 'S' CONCAT DIGITS(PDELSS) CONCAT '/' CONCAT DIGITS(PDELAA) ELSE '' END,
                   PDQDLI, PDSOLD, F4TRS, TRIM(F4OBS) CONCAT ' ' CONCAT TRIM(F4OBS2) CONCAT ' ' CONCAT TRIM(F4OBS3)
            FROM {b}.EXP020 WHERE {Cle} AND F4DCLE = ? ORDER BY F4NLIG
            """, [new("Ligne", Genre.Entier), new("Destinataire"), new("CP"), new("Ville"), new("Pays"), new("Quantité", Genre.Entier),
                  new("Date", Genre.Date), new("Semaine"), new("Livrée", Genre.Entier), new("Soldée", Genre.OuiNon),
                  new("Transporteur", Genre.Entier), new("Observations")])],

        "DOS520" => [new("Éléments", $"""
            SELECT F3LIG, F3DESI, F3QTEE, TRIM(F3SORT) CONCAT ' ' CONCAT TRIM(F3SSOR), F3GRAM, F3COUL, F3FOUB,
                   F3LRFP, F3HAFP, F3LRFT, F3HAFT, F3LRFO, F3HAFO, F3LRFF, F3HAFF, F3POSE,
                   CASE WHEN F3CRO <> 0 OR F3CVO <> 0 THEN TRIM(CHAR(F3CRO)) CONCAT ' / ' CONCAT TRIM(CHAR(F3CVO)) ELSE '' END,
                   F3SECP, F3SECS, F3QTNF, F3QTML, F3QTE, F3US
            FROM {b}.AB003 WHERE {Cle} AND F3DCLE = ? ORDER BY F3LIG
            """, [new("Ligne", Genre.Entier), new("Élément"), new("Quantité", Genre.Entier), new("Sorte"), new("Grammage", Genre.Entier),
                  new("Coloris"), new("F/B"), new("Format papier", Genre.Format), new("Format tirage", Genre.Format),
                  new("Format ouvert", Genre.Format), new("Format fini", Genre.Format), new("Poses", Genre.Entier), new("Couleurs R / V"),
                  new("Machine"), new("Machine 2"), new("Feuilles", Genre.Nombre), new("Mètres", Genre.Nombre), new("Qté US", Genre.Nombre),
                  new("US")])],

        "DOS530" => [new("Matières", $"""
            SELECT a.F2LIG, a.F2MAT, CASE WHEN a.F2MAT <> 0 THEN COALESCE(c.GNOM, a.F2LIB) ELSE a.F2LIB END, a.F2TXT, a.F2QTE,
                   a.F2TSTO, a.F2DEP, a.F2WRES, a.F2RES, {Date3("a.F2AARE", "a.F2MMRE", "a.F2JJRE")}
            FROM {b}.AB002 a
            LEFT OUTER JOIN {b}.C000F c ON c.RSOC = a.RSOC AND c.RMATIE = a.F2MAT
            WHERE a.RSOC = ? AND a.RDOSS = ? AND a.F2DCLE = ? ORDER BY a.F2LIG
            """, [new("Ligne", Genre.Entier), new("Matière", Genre.Entier), new("Libellé"), new("Texte"), new("Quantité", Genre.Nombre),
                  new("Type de stock"), new("Dépôt", Genre.Entier), new("À réserver", Genre.OuiNon), new("Réservation", Genre.Entier),
                  new("Date prévue", Genre.Date)])],

        "DOS540" => [new("Sous-traitances", $"""
            SELECT F6LIG, F6FRN, F6LBF, F6OPE, F6LBO, F6TXT, F6QTE
            FROM {b}.AB006 WHERE {Cle} AND F6DCLE = ? ORDER BY F6LIG
            """, [new("Ligne", Genre.Entier), new("Fournisseur", Genre.Entier), new("Libellé fournisseur"), new("Opération", Genre.Entier),
                  new("Libellé opération"), new("Texte"), new("Quantité", Genre.Entier)])],

        "DOS570" => [new("Données de fabrication", $"""
            SELECT F7TYPD, F7EMBP, F7CART, F7KRAF, F7THER, F7PALT, F7PDSU, F7DIV
            FROM {b}.AB007 WHERE {Cle} AND F7DCLE = ?
            """, [new("Type de produit"), new("Emballage par", Genre.Entier), new("Carton par", Genre.Entier), new("Sous kraft", Genre.OuiNon),
                  new("Thermo", Genre.OuiNon), new("Sur palette", Genre.OuiNon), new("Poids de l'UC", Genre.Nombre), new("Divers")])],

        "DOS560" => [
            // Huit lignes de texte dans une seule ligne AB0011 : une ligne affichée par colonne, dans l'ordre
            new("Texte technique", $"""
                SELECT CCTXT1, CCTXT2, CCTXT3, CCTXT4, CCTXT5, CCTXT6, CCTXT7, CCTXT8 FROM {b}.AB0011 WHERE {Cle} AND CCDCLE = ?
                """, [new("Texte")], Texte: true, Vide: "Pas de texte technique."),
            new("Impression du texte", $"""
                SELECT CCIARC, CCIBL, CCIFAC FROM {b}.AB0011 WHERE {Cle} AND CCDCLE = ?
                """, [new("Sur l'ARC", Genre.OuiNon), new("Sur le BL", Genre.OuiNon), new("Sur la facture", Genre.OuiNon)])],

        "DOS550" => [new("Compléments de facturation", $"""
            SELECT F4LIG, F4CL, F4DES, F4QTE, F4UT, F4PU, F4REM, F4FACT, F4NFAC, {Date3("F4DFAA", "F4DFAM", "F4DFAJ")}
            FROM {b}.AB004 WHERE {Cle} AND F4DCLE = ? ORDER BY F4LIG
            """, [new("Ligne", Genre.Entier), new("Code ligne"), new("Désignation"), new("Quantité", Genre.Entier), new("Unité"),
                  new("Prix unitaire", Genre.Nombre), new("% remise", Genre.Entier), new("Facturé", Genre.OuiNon),
                  new("Facture", Genre.Entier), new("Date de facture", Genre.Date)])],

        "DOS595" => [new("Bons à graver / à tirer", $"""
            SELECT TRIM(F9ART) CONCAT CASE WHEN F9IND <> ' ' THEN ' ' CONCAT F9IND ELSE '' END, F9LIG, F9DTCD, F9DTRP, F9DTRR,
                   F9DTEP, F9DTER, F9DTR, F9DTL, F9ACT, TRIM(F9OBS) CONCAT ' ' CONCAT TRIM(F9OBSBG1) CONCAT ' ' CONCAT TRIM(F9OBSBG2)
            FROM {b}.AB009 WHERE {Cle} AND F9DCLE = ? ORDER BY F9ART, F9IND, F9LIG
            """, [new("Article"), new("Ligne", Genre.Entier), new("Créé le", Genre.Date), new("Documents prévus", Genre.Date),
                  new("Documents reçus", Genre.Date), new("Envoi prévu", Genre.Date), new("Envoyé le", Genre.Date),
                  new("Retour", Genre.Date), new("Relance", Genre.Date), new("Action"), new("Observations")])],

        "ARC100" => [new("ARC du dossier", $"""
            SELECT TAEDIT, TAEMAI, TANMAI, TASUBJ, TAFMTM, TAEFAX, TANFAX
            FROM {b}.ARC100F WHERE {Cle} AND RDCLE = ?
            """, [new("À éditer", Genre.OuiNon), new("À envoyer par e-mail", Genre.OuiNon), new("Adresse e-mail"), new("Objet"),
                  new("Format"), new("À faxer", Genre.OuiNon), new("Fax")], Vide: "Pas d'ARC préparé pour ce dossier.")],

        "DOS596" => [new("Texte libre", $"""
            SELECT F14TXT FROM {b}.AB0014 WHERE {Cle} AND F14CLE = ? ORDER BY F14LIG
            """, [new("Texte")], Texte: true, Vide: "Pas de texte libre.")],

        "DOSREP" => [new("Répartition des articles sur les planches", $"""
            SELECT d.LALIG, TRIM(l.LAART) CONCAT CASE WHEN l.LAIND <> ' ' THEN ' ' CONCAT l.LAIND ELSE '' END, d.LDEMBP,
                   d.LDPOS1, d.LDPOS2, d.LDPOS3, d.LDPOS4, d.LDPOS5, d.LDPOS6, d.LDPOS7, d.LDPOS8, d.LDPOS9, d.LDPO10, d.LDPO11,
                   d.LDPO12, d.LDPO13, d.LDPO14, d.LDPO15
            FROM {b}.ABREPD d
            LEFT OUTER JOIN {b}.AB0020 l ON l.RSOC = d.RSOC AND l.RDOSS = d.RDOSS AND l.LADCLE = d.LADCLE AND l.LALIG = d.LALIG
            WHERE d.RSOC = ? AND d.RDOSS = ? AND d.LADCLE = ? ORDER BY d.LALIG
            """, [new("Ligne", Genre.Entier), new("Article"), new("Emballage par", Genre.Entier), new("Poses par planche", Genre.Poses)])],

        "DOSMAQ" => [new("Maquettes", $"""
            SELECT F9LIG, {Date3("F9DTEA", "F9DTEM", "F9DTEJ")}, {Date3("F9DTRA", "F9DTRM", "F9DTRJ")}, {Date3("F9DTLA", "F9DTLM", "F9DTLJ")},
                   F9NJRL, F9OBS
            FROM {b}.ABMAQ WHERE {Cle} AND F9DCLE = ? ORDER BY F9LIG
            """, [new("Ligne", Genre.Entier), new("Envoyée le", Genre.Date), new("Retour", Genre.Date), new("Relance", Genre.Date),
                  new("Jours de relance", Genre.Entier), new("Observation")])],

        "DOSAFC" => [new("Outillage", $"""
            SELECT LALIG, RNFICO, FCBOX, FCREFC,
                   TRIM(TRIM(FCFAD1) CONCAT ' ' CONCAT TRIM(FCFAD2) CONCAT ' ' CONCAT TRIM(FCFAD3) CONCAT ' ' CONCAT TRIM(FCFAD4) CONCAT ' ' CONCAT TRIM(FCFAD5)),
                   TRIM(TRIM(FCGAU1) CONCAT ' ' CONCAT TRIM(FCGAU2) CONCAT ' ' CONCAT TRIM(FCGAU3) CONCAT ' ' CONCAT TRIM(FCGAU4) CONCAT ' ' CONCAT TRIM(FCGAU5)),
                   FC1FF, FC2FF, FCDBAD
            FROM {b}.AFC020 WHERE RSOC = ? AND FCDOSS = ? AND FCDCLE = ? ORDER BY LALIG
            """, [new("Ligne", Genre.Entier), new("Fiche", Genre.Entier), new("Box"), new("Réf. client"), new("Fers à dorer"),
                  new("Gaufrages"), new("Format fini", Genre.Format), new("BAT découpe", Genre.Date)],
            Vide: "Pas d'outillage enregistré : bouton « 🧰 Outillage » pour le saisir.")],

        "GAMME" => [new("Gamme opératoire (Direct Planning)", $"""
            SELECT CNSEQ, CSECT, COPEDP, CQTE, CTPSF, CTPSP, CTPSA, CDATP, CDATC, CDATR, CPLAN, CTPSE, COBS
            FROM {b}.ABDIRP WHERE {Cle} AND CCDCLE = ? ORDER BY CNSEQ
            """, [new("Séquence", Genre.Entier), new("Poste"), new("Opération"), new("Quantité", Genre.Entier),
                  new("Calage (h)", Genre.Nombre), new("Roulage (h)", Genre.Nombre), new("Après (h)", Genre.Nombre),
                  new("Début planifié", Genre.Date), new("Fin calculée", Genre.Date), new("Fin réelle", Genre.Date),
                  new("Planifiée", Genre.OuiNon), new("Temps effectué (h)", Genre.Nombre), new("Observations")],
            Vide: "Pas de gamme saisie.")],

        _ => [],
    };

    // Codes des chapitres dont le contenu est lu ici (DOS500 et DOS591 sont lus avec la fiche)
    internal static bool EstLisible(string code) => Definitions(code, "B").Count > 0;

    // Dossier de fabrication accessible : types 1 et 2, du représentant imposé s'il y en a un (même règle pour la fiche,
    // ConsultationDossiersDb2) ; paramètres : société, n°, clé, puis le représentant
    internal static string FiltreAcces(string alias, int? representant) =>
        $"{alias}.RSOC = ? AND {alias}.RDOSS = ? AND {alias}.CCDCLE = ? AND {alias}.CCTYPC IN ('1', '2')" +
        (representant is null ? "" : $" AND {alias}.CCREP = ?");

    // null si le dossier n'existe pas, n'est pas de type 1 ou 2 ou n'est pas au représentant imposé ; vide si le chapitre
    // n'est pas encore repris
    public async Task<IReadOnlyList<TableauChapitre>?> LireAsync(int societe, int numero, string cle, string code, int? representant,
        CancellationToken ct)
    {
        var b = BaseDb2.Bibliotheque(config);
        var definitions = Definitions(code, b);
        if (definitions.Count == 0) return [];   // chapitre pas encore repris : rien à lire
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        await using (var rd = await Db2Production.Lire(cnx, null,
            $"SELECT 1 FROM {b}.AB001 a WHERE {FiltreAcces("a", representant)}",
            ct, acces))
        {
            if (!await rd.ReadAsync(ct)) return null;
        }

        var tableaux = new List<TableauChapitre>();
        foreach (var d in definitions)
        {
            // Toutes les requêtes ont exactement trois paramètres : société, n°, clé (vérifié par les tests)
            var lignes = new List<IReadOnlyList<string>>();
            await using var rd = await Db2Production.Lire(cnx, null, d.Sql, ct, societe, numero, cle);
            while (await rd.ReadAsync(ct))
            {
                if (d.Texte) lignes.AddRange(LignesTexte(rd));
                else lignes.Add(Ligne(rd, d.Colonnes));
            }
            if (d.Texte) lignes = SansLignesVidesALaFin(lignes);
            tableaux.Add(new TableauChapitre(d.Titre, [.. d.Colonnes.Select(c => new ColonneTableau(c.Libelle, c.AlignerADroite))], lignes,
                d.Texte, d.Vide));
        }
        return tableaux;
    }

    // Nombre de « ? » de chaque requête d'un chapitre (contrôle des tests : toujours société, n°, clé)
    internal static IEnumerable<int> NombresDeParametres(string code) => Definitions(code, "B").Select(d => d.Sql.Count(ch => ch == '?'));

    // Texte : une ligne par colonne lue, gardée avec ses espaces de tête (mis en page à l'espace près)
    private static List<IReadOnlyList<string>> LignesTexte(DbDataReader rd) =>
        [.. Enumerable.Range(0, rd.FieldCount).Select(i => (IReadOnlyList<string>)[rd.IsDBNull(i) ? "" : Convert.ToString(rd.GetValue(i))!.TrimEnd()])];

    internal static IReadOnlyList<string> Ligne(DbDataReader rd, Colonne[] colonnes)
    {
        var valeurs = new List<string>(colonnes.Length);
        var i = 0;
        foreach (var c in colonnes)
        {
            valeurs.Add(c.Genre switch
            {
                Genre.Entier => Entier(rd.Nombre(i)),
                Genre.Nombre => Nombre(rd.Nombre(i)),
                Genre.Date => BaseDb2.DateAAAAMMJJ(rd.Entier(i))?.ToString("dd/MM/yyyy") ?? "",
                Genre.OuiNon => rd.Texte(i) == "O" ? "Oui" : "",
                Genre.Format => Format(rd.Nombre(i), rd.Nombre(i + 1)),
                Genre.Poses => Poses(Enumerable.Range(i, 15).Select(rd.Nombre).ToList()),
                _ => rd.Texte(i),
            });
            i += c.Largeur;
        }
        return valeurs;
    }

    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    internal static string Entier(decimal v) => v == 0 ? "" : v.ToString("N0", Fr);
    internal static string Nombre(decimal v) => v == 0 ? "" : v.ToString("#,0.###", Fr);
    internal static string Format(decimal largeur, decimal hauteur) =>
        largeur == 0 && hauteur == 0 ? "" : $"{largeur.ToString("0.##", Fr)} × {hauteur.ToString("0.##", Fr)}";

    // Poses par planche : « 1:2 · 3:1 » (planches sans pose omises)
    internal static string Poses(IReadOnlyList<decimal> poses) =>
        string.Join(" · ", poses.Select((p, i) => (Planche: i + 1, Poses: p)).Where(x => x.Poses != 0)
            .Select(x => $"{x.Planche}:{x.Poses.ToString("0", Fr)}"));

    private static List<IReadOnlyList<string>> SansLignesVidesALaFin(List<IReadOnlyList<string>> lignes)
    {
        var n = lignes.Count;
        while (n > 0 && lignes[n - 1].All(string.IsNullOrWhiteSpace)) n--;
        return lignes[..n];
    }
}

using System.Data.Common;
using System.Text;
using Microsoft.Extensions.Configuration;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.ListesDeChoix;

// =====================================================================
// Listes de choix (recherches F4 / bouton « … ») des référentiels partagés par tous les modules.
// Reprise des fenêtres FEN_Rec* du projet WinDev ComposantsExternes, en SQL paramétré.
// La société vient toujours de la session.
//
// Recherche par mots (comme les FEN_Rec* WinDev) : chaque mot doit figurer dans une des zones de recherche ;
// un mot terminé par « * » doit COMMENCER une zone (« DUP* »). Les grandes listes (clients, prospects,
// dossiers, papiers, matières, fournisseurs) demandent un mot ; les petites s'affichent en entier.
// =====================================================================
public enum ListeChoix
{
    Client, Prospect, Profil, Categorie, SousCategorie, Fabricant, Representant, Norme, Dossier,
    Papier, Sorte, SousSorte, Coloris, MachineTirage, Section, Operation, Matiere, Fournisseur,
    OperationSousTraitance, MotifEchec, Article, AdresseArc, AdresseLivraison, Modele, CheminFaconnage, Transporteur,
    CodeStatistique, NatureSousTraitance, Process, Emplacement, ModeleEtiquette, FormeDecoupe, OutilDorure, OutilGaufrage, Devis, Contact,
    MatiereRecherche, EtudeImposition, OutilForme,
}

public interface IListesDeChoix
{
    // Parent : catégorie (sous-catégorie), sorte (sous-sorte), section (opération), fournisseur (opération STR),
    // compte général et compte client séparés par un blanc (article : articles de ce client seulement, facultatif ;
    // adresses : adresses de ce client, obligatoire)
    Task<ResultatChoix> RechercherAsync(ListeChoix liste, string? recherche, string? parent = null, CancellationToken ct = default);
}

public sealed record ColonneChoix(string Libelle, bool Nombre = false);

// Codes : valeurs renvoyées au champ (client : compte général puis auxiliaire) ; Valeurs : une par colonne.
// Inactif : ligne affichée en rouge (client fermé…).
public sealed record LigneChoix(IReadOnlyList<string> Codes, IReadOnlyList<string> Valeurs, bool Inactif = false)
{
    public string Code => Codes.Count > 0 ? Codes[0] : "";
}

public sealed record ResultatChoix(
    string Titre,
    IReadOnlyList<ColonneChoix> Colonnes,
    IReadOnlyList<LigneChoix> Lignes,
    bool RechercheObligatoire,       // grande liste : rien tant qu'aucun mot n'est saisi
    bool Tronque,
    string? Message = null);

internal sealed class ListesDeChoixDb2(IConfiguration config, IUtilisateurCourant utilisateur) : IListesDeChoix
{
    private const int Maximum = 200;

    private sealed record Definition(
        string Titre, ColonneChoix[] Colonnes, bool RechercheObligatoire,
        Func<string, Requete> Sql,                // bibliothèque → requête de base (WHERE déjà ouvert)
        string[] ZonesRecherche,                  // zones texte comparées aux mots
        string? ZoneNumero,                       // zone comparée à un mot entièrement numérique
        string Tri,
        int NbCodes = 1,
        string? ZoneParent = null,
        bool ParentNumerique = false,
        int? ColonneInactif = null);              // index de la colonne SQL qui marque une ligne inactive (≠ 0)

    private sealed record Requete(string Select, bool AvecSociete = true);

    // Avant Definitions, qui s'en sert (initialisation dans l'ordre)
    private static readonly ColonneChoix[] ColonnesAdresse =
        [new("N°", true), new("Raison sociale"), new("Rue"), new("CP"), new("Ville"), new("Pays")];

    private static readonly Dictionary<ListeChoix, Definition> Definitions = new()
    {
        [ListeChoix.Client] = new("Choix d'un client",
            [new("Compte", true), new("Aux.", true), new("Mot directeur"), new("Nom"), new("CP"), new("Ville"), new("Téléphone")],
            true, b => new($"SELECT RGEN, RCLI, CMODIR, CNOM, CPOSTA, CVILLE, CTELEP, CDFERM FROM {b}.AA0003 WHERE RSOC = ? AND CTAG <> '*'"),
            ["CNOM", "CMODIR", "CTELEP", "CVILLE", "CPOSTA"], "RCLI", "CNOM", NbCodes: 2, ColonneInactif: 7),
        [ListeChoix.Prospect] = new("Choix d'un prospect",
            [new("N°", true), new("Mot directeur"), new("Raison sociale"), new("CP"), new("Ville")],
            true, b => new($"SELECT RPROSP, DMODIR, DRS, DPOSTA, DVILLE FROM {b}.AX00F WHERE RSOC = ? AND DTAG <> '*'"),
            ["DRS", "DMODIR", "DTELEP", "DVILLE", "DPOSTA"], "RPROSP", "DRS"),
        [ListeChoix.Profil] = new("Choix d'un profil",
            [new("Profil"), new("Nom")],
            false, b => new($"SELECT RPRF, ACNOM FROM {b}.AI00F WHERE 1 = 1", AvecSociete: false),
            ["RPRF", "ACNOM"], null, "RPRF"),
        [ListeChoix.Categorie] = new("Choix d'une catégorie",
            [new("Catégorie"), new("Libellé")],
            false, b => new($"SELECT RCAT, TLIB1 FROM {b}.AA0009 WHERE RSOC = ? AND TTAG <> '*' AND RCAT <> '$1' AND RCAT <> '$2'"),
            ["RCAT", "TLIB1"], null, "RCAT"),
        // Lot S5c : chemins de façonnage (DEV066E), écran 0 de DEV100
        [ListeChoix.CheminFaconnage] = new("Choix d'un chemin de façonnage",
            [new("Chemin"), new("Libellé")],
            false, b => new($"SELECT CFCHEM, CFLIB FROM {b}.DEV066E WHERE RSOC = ?"),
            ["CFCHEM", "CFLIB"], null, "CFCHEM"),
        [ListeChoix.SousCategorie] = new("Choix d'une sous-catégorie",
            [new("Sous-catégorie"), new("Catégorie"), new("Libellé"), new("Libellé 2")],
            false, b => new($"SELECT RSCAT, RCAT, TLIB1, TLIB2 FROM {b}.AE0003 WHERE RSOC = ? AND TTAG <> '*'"),
            ["RSCAT", "TLIB1", "TLIB2"], null, "RCAT, RSCAT", ZoneParent: "RCAT"),
        [ListeChoix.Fabricant] = new("Choix d'un fabricant",
            [new("Initiales"), new("Nom")],
            false, b => new($"SELECT ACINI, ACNOM FROM {b}.AI00F WHERE ACFAB = 'O'", AvecSociete: false),
            ["ACINI", "ACNOM"], null, "ACINI"),
        [ListeChoix.Representant] = new("Choix d'un représentant",
            [new("N°", true), new("Nom")],
            false, b => new($"SELECT RREPR, INOM FROM {b}.B000F WHERE RSOC = ? AND ITAG <> '*'"),
            ["INOM"], "RREPR", "RREPR"),
        [ListeChoix.Transporteur] = new("Choix d'un transporteur",
            [new("N°", true), new("Nom"), new("Ville")],
            false, b => new($"SELECT RTRANS, MNOM, MVILLE FROM {b}.B200F WHERE RSOC = ? AND MTAG <> '*'"),
            ["MNOM", "MVILLE"], "RTRANS", "RTRANS"),
        [ListeChoix.Norme] = new("Choix d'une norme",
            [new("Norme"), new("Désignation")],
            false, b => new($"SELECT DISTINCT NOCOD, NODES FROM {b}.NOR010F WHERE RSOC = ?"),
            ["NOCOD", "NODES"], null, "NOCOD"),
        [ListeChoix.Dossier] = new("Choix d'un dossier (OF)",
            [new("Dossier", true), new("Clé"), new("Désignation"), new("Client"), new("Date"), new("Réf. commande")],
            true, b => new($"""
                SELECT a.RDOSS, a.CCDCLE, a.CCDES1, b.CMODIR,
                       DIGITS(a.CCDATJ) || '/' || DIGITS(a.CCDATM) || '/' || DIGITS(a.CCDATA), a.CCREFC
                FROM {b}.AB001 a LEFT OUTER JOIN {b}.AA0003 b ON a.RSOC = b.RSOC AND a.RGEN = b.RGEN AND a.RCLI = b.RCLI
                WHERE a.RSOC = ?
                """),
            ["a.CCDES1", "b.CMODIR", "a.CCREFC"], "a.RDOSS", "a.RDOSS DESC"),
        // Lot S5b : fiches modèle (MOD010, premier indice de chaque modèle, comme SPCREmod) ; codes : modèle, compte, client
        [ListeChoix.Modele] = new("Choix d'un modèle",
            [new("Modèle", true), new("Compte", true), new("Aux.", true), new("Désignation"), new("Désignation 2"), new("Cat."),
             new("S.-cat."), new("Client")],
            true, b => new($"""
                SELECT a.RMODEL, a.MGEN, a.MCLI, a.MDES1, a.MDES2, a.MCAT, a.MSCAT, c.CNOM
                FROM {b}.MOD010 a LEFT OUTER JOIN {b}.AA0003 c ON a.RSOC = c.RSOC AND a.MGEN = c.RGEN AND a.MCLI = c.RCLI
                WHERE a.RSOC = ? AND a.MTAG <> '*'
                  AND a.RINDIC = (SELECT MIN(x.RINDIC) FROM {b}.MOD010 x WHERE x.RSOC = a.RSOC AND x.RMODEL = a.RMODEL)
                """),
            ["a.MDES1", "a.MDES2", "c.CNOM"], "a.RMODEL", "a.RMODEL DESC", NbCodes: 3),
        [ListeChoix.Papier] = new("Choix d'un papier",
            [new("Papier", true), new("Sorte"), new("Sous-sorte"), new("Libellé"), new("Grammage", true), new("Coloris"),
             new("Laize", true), new("Hauteur", true)],
            true, b => new($"""
                SELECT a.RPAPIE, a.FSORTE, a.FSSORT, c.TLIB1, a.FGRAMM, a.FCOLOR, a.FLAIZE, a.FHAUT
                FROM {b}.B7000F a
                LEFT OUTER JOIN {b}.AE0004 c ON a.RSOC = c.RSOC AND a.FSORTE = c.RSORTE AND a.FSSORT = c.RSSORT
                WHERE a.RSOC = ? AND a.FTAG = ' '
                """),
            ["a.FSORTE", "a.FSSORT", "c.TLIB1", "a.FCOLOR"], "a.RPAPIE", "a.RPAPIE"),
        [ListeChoix.Sorte] = new("Choix d'une sorte", [new("Sorte"), new("Libellé")], false,
            b => new($"SELECT RARG, TLIB1 FROM {b}.AA00081 WHERE RSOC = ? AND TTAG <> '*' AND RTABLE = 'SP'"),
            ["RARG", "TLIB1", "TLIBR"], null, "RARG"),
        [ListeChoix.Coloris] = new("Choix d'un coloris", [new("Coloris"), new("Libellé")], false,
            b => new($"SELECT RARG, TLIB1 FROM {b}.AA00081 WHERE RSOC = ? AND TTAG <> '*' AND RTABLE = 'KL'"),
            ["RARG", "TLIB1", "TLIBR"], null, "RARG"),
        // Saisie d'un article (revue du 09/11) : codes statistiques (parent : table A1, A2 ou A3), nature de sous-traitance, process
        [ListeChoix.CodeStatistique] = new("Choix d'un code statistique", [new("Code"), new("Libellé")], false,
            b => new($"SELECT RARG, TLIB1 FROM {b}.AA00081 WHERE RSOC = ? AND TTAG <> '*'"),
            ["RARG", "TLIB1"], null, "RARG", ZoneParent: "RTABLE"),
        [ListeChoix.NatureSousTraitance] = new("Choix d'une nature de sous-traitance", [new("Code"), new("Libellé")], false,
            b => new($"SELECT RARG, TLIB1 FROM {b}.AA00081 WHERE RSOC = ? AND TTAG <> '*' AND RTABLE = 'NS'"),
            ["RARG", "TLIB1"], null, "RARG"),
        [ListeChoix.Process] = new("Choix d'un process", [new("Process", true), new("Désignation")], false,
            b => new($"SELECT RPROCESS, PRDES1 FROM {b}.PRC100 WHERE RSOC = ?"),
            ["PRDES1"], "RPROCESS", "RPROCESS"),
        // Répartition d'un dossier (DOSREP, FDD010R) : formes non détruites
        [ListeChoix.FormeDecoupe] = new("Choix d'une forme de découpe", [new("Forme", true), new("Réf. usuelle"), new("Désignation"), new("Poses", true)],
            true, b => new($"SELECT FDFORME, FDREFUS, FDDES, FDPOSES FROM {b}.FDD010 WHERE RSOC = ? AND FDDATD = 0"),
            ["FDREFUS", "FDDES"], "FDFORME", "FDFORME"),
        // Recette du 27/11 : outil d'un élément du devis (POU100, appelé par F4 de DEV100) : outils de FOU001P ; parent
        // « compte client » : outils du client et outils sans client (ÉCART : POU100 ne gardait que ceux du client)
        [ListeChoix.OutilForme] = new("Choix d'un outil",
            [new("Outil", true), new("Machine"), new("Largeur", true), new("Hauteur", true), new("Poses", true), new("Client"), new("Observations")],
            false, b => new($"""
                SELECT a.ONOUT, a.OMAC, a.OFMTLA, a.OFMTHA, a.OPOLZE * a.OPODVL,
                       CASE WHEN a.OCLI <> 0 THEN TRIM(CHAR(a.OGEN)) || ' ' || TRIM(CHAR(a.OCLI)) ELSE '' END, a.OOBSE
                FROM {b}.FOU001P a WHERE a.RSOC = ?
                """),
            ["a.OOBSE", "a.ONCLAS", "a.OMAC"], "a.ONOUT", "a.ONOUT"),
        // Répartition d'un dossier (DOSREP F4 sur l'étude, ETU010R ; revue du 17/11) : études d'imposition non soldées, les plus
        // récentes d'abord ; la colonne Dossier montre celles déjà rattachées (refusées à l'enregistrement si c'est un autre dossier)
        [ListeChoix.EtudeImposition] = new("Choix d'une étude d'imposition",
            [new("Étude", true), new("Date"), new("Désignation"), new("Client"), new("Dossier")],
            false, b => new($"""
                SELECT a.RETUDE,
                       CASE WHEN a.ETDATC > 0 THEN SUBSTR(DIGITS(a.ETDATC), 7, 2) || '/' || SUBSTR(DIGITS(a.ETDATC), 5, 2) || '/' || SUBSTR(DIGITS(a.ETDATC), 1, 4) ELSE '' END,
                       a.ETDES1, COALESCE(b.CMODIR, ''),
                       CASE WHEN a.ETDOSS > 0 THEN DIGITS(a.ETDOSS) || '/' || a.ETDCLE ELSE '' END
                FROM {b}.ETU010E a LEFT OUTER JOIN {b}.AA0003 b ON a.RSOC = b.RSOC AND a.RGEN = b.RGEN AND a.RCLI = b.RCLI
                WHERE a.RSOC = ? AND a.ETSOLD <> 'O'
                """),
            ["a.ETDES1", "b.CMODIR"], "a.RETUDE", "a.RETUDE DESC"),
        // Outillage d'un dossier (DOSAFC, POU050R) : outils FOU010 destinés à la dorure (D) ou au gaufrage (G, R, E, A)
        [ListeChoix.OutilDorure] = new("Choix d'un fer à dorer", [new("Outil"), new("Désignation"), new("Dest.")], true,
            b => new($"SELECT DGOUT, DGDES, DGDEST FROM {b}.FOU010 WHERE RSOC = ? AND DGDEST = 'D'"),
            ["DGOUT", "DGDES"], null, "DGOUT"),
        [ListeChoix.OutilGaufrage] = new("Choix d'un outil de gaufrage", [new("Outil"), new("Désignation"), new("Dest.")], true,
            b => new($"SELECT DGOUT, DGDES, DGDEST FROM {b}.FOU010 WHERE RSOC = ? AND DGDEST IN ('G', 'R', 'E', 'A')"),
            ["DGOUT", "DGDES"], null, "DGOUT"),
        // Onglets « Appro/Stock » et « Étiquettes » de la saisie d'un article (FEN_RecEmplacement, FEN_RecModeleEtiq)
        [ListeChoix.Emplacement] = new("Choix d'un emplacement", [new("Emplacement"), new("Libellé")], true,
            b => new($"SELECT DISTINCT ESEMP, ESLIB FROM {b}.STO050 WHERE RSOC = ?"),
            ["ESEMP", "ESLIB"], null, "ESEMP"),
        [ListeChoix.ModeleEtiquette] = new("Choix d'un modèle d'étiquette", [new("Modèle"), new("Observations"), new("Client")], false,
            b => new($"SELECT a.EMMODL, a.EMOBS, COALESCE(c.CMODIR, '') FROM {b}.ETI010 a LEFT OUTER JOIN {b}.AA0003 c ON c.RSOC = a.RSOC AND c.RGEN = a.EMGEN AND c.RCLI = a.EMCLI WHERE a.RSOC = ?"),
            ["a.EMMODL", "a.EMOBS"], null, "a.EMMODL"),
        [ListeChoix.MotifEchec] = new("Choix d'un motif d'échec", [new("Motif"), new("Libellé")], false,
            b => new($"SELECT RARG, TLIB1 FROM {b}.AA00081 WHERE RSOC = ? AND TTAG <> '*' AND RTABLE = 'ME'"),
            ["RARG", "TLIB1", "TLIBR"], null, "RARG"),
        [ListeChoix.SousSorte] = new("Choix d'une sous-sorte",
            [new("Sous-sorte"), new("Sorte"), new("Libellé"), new("Libellé 2")],
            false, b => new($"SELECT RSSORT, RSORTE, TLIB1, TLIB2 FROM {b}.AE0004 WHERE RSOC = ? AND TTAG <> '*'"),
            ["RSSORT", "TLIB1", "TLIB2"], null, "RSORTE, RSSORT", ZoneParent: "RSORTE"),
        [ListeChoix.MachineTirage] = new("Choix d'une machine de tirage", [new("Section"), new("Libellé")], false,
            b => new($"SELECT RSECT, RSLIB FROM {b}.C800F WHERE RSOC = ? AND RSTAG <> '*' AND RSMCHT = 'O'"),
            ["RSECT", "RSLIB"], null, "RSECT"),
        [ListeChoix.Section] = new("Choix d'une machine (section)", [new("Section"), new("Libellé")], false,
            b => new($"SELECT RSECT, RSLIB FROM {b}.C800F WHERE RSOC = ? AND RSTAG <> '*' AND RREEL = 'O'"),
            ["RSECT", "RSLIB"], null, "RSECT"),
        [ListeChoix.Operation] = new("Choix d'une opération", [new("Opération", true), new("Libellé")], false,
            b => new($"SELECT b.ROPE, b.OLIB FROM {b}.D000F b WHERE b.RSOC = ?"),
            ["b.OLIB"], "b.ROPE", "b.ROPE"),
        [ListeChoix.Matiere] = new("Choix d'une matière",
            [new("Matière", true), new("Libellé"), new("Famille"), new("Sous-famille")],
            true, b => new($"SELECT RMATIE, GNOM, GFAMIL, GSSFAM FROM {b}.C000F WHERE RSOC = ? AND GTAG <> '*'"),
            ["GNOM", "GDES2"], "RMATIE", "GNOM"),
        // Réponse « (F4) » d'une rubrique de devis (revue du 17/11) : matières d'un code de recherche (parent = C000F.GCRECD),
        // liste entière (la liste de suggestions de la zone ne montrait que la réponse déjà choisie)
        [ListeChoix.MatiereRecherche] = new("Choix d'une matière",
            [new("Matière", true), new("Libellé"), new("Famille"), new("Sous-famille")],
            false, b => new($"SELECT RMATIE, GNOM, GFAMIL, GSSFAM FROM {b}.C000F WHERE RSOC = ? AND GTAG <> '*'"),
            ["GNOM", "GDES2"], "RMATIE", "RMATIE", ZoneParent: "GCRECD"),
        [ListeChoix.Fournisseur] = new("Choix d'un fournisseur",
            [new("N°", true), new("Mot directeur"), new("Raison sociale"), new("Ville")],
            true, b => new($"SELECT RFOURN, PMOT, PRS, PVILLE FROM {b}.B500F WHERE RSOC = ? AND PTAG <> '*'"),
            ["PRS", "PMOT", "PVILLE"], "RFOURN", "PRS"),
        [ListeChoix.OperationSousTraitance] = new("Choix d'une opération de sous-traitance",
            [new("Opération", true), new("Libellé"), new("Prix fixe", true), new("Prix prop.", true), new("Qté prop.", true)],
            false, b => new($"SELECT ROPE, HLIB, HPRFIX, HPRPRO, HQTEPR FROM {b}.AZ00F WHERE RSOC = ? AND HTAG <> '*'"),
            ["HLIB"], "ROPE", "ROPE", ZoneParent: "RFOURN", ParentNumerique: true),
        // Articles (FEN_RecArticle) : code, désignation ou référence imprimée ; remplacés ou clôturés (AREMPL C / O) en rouge
        // En-tête d'un dossier de fabrication (revue du 16/11) : devis du client du dossier (parent « compte client »), les plus
        // récents d'abord ; codes : devis, version, hypothèse
        [ListeChoix.Devis] = new("Choix d'un devis",
            [new("Devis", true), new("Version", true), new("Hyp.", true), new("Désignation"), new("Quantité", true), new("Date"), new("Dossier")],
            false, b => new($"""
                SELECT DISTINCT a.RDEV, a.RVERS, a.RHYPO, a.DEDES1, a.DEQTED,
                       DIGITS(a.DEDATJ) || '/' || DIGITS(a.DEDATM) || '/' || DIGITS(a.DEDATA),
                       COALESCE((SELECT MAX(DIGITS(d.RDOSS) || '/' || d.CCDCLE) FROM {b}.AB001 d
                                 WHERE d.RSOC = a.RSOC AND d.CCDEV = a.RDEV AND d.CCVERS = a.RVERS AND d.CCHYP = a.RHYPO), '')
                FROM {b}.D5000F a
                WHERE a.RSOC = ? AND a.DETAG <> '*'
                """),
            ["a.DEDES1", "a.DEDES2"], "a.RDEV", "a.RDEV DESC, a.RVERS, a.RHYPO", NbCodes: 3),
        // Interlocuteur d'un dossier (revue du 16/11) : contacts du client (PRT051F, parent « compte client »), comme le devis
        [ListeChoix.Contact] = new("Choix d'un interlocuteur",
            [new("Interlocuteur"), new("Téléphone"), new("E-mail")],
            false, b => new($"""
                SELECT TRIM(TRIM(a.CNCIV) || ' ' || TRIM(a.CNNOM)), a.CNTELP, a.CNEMAI
                FROM {b}.PRT051F a
                WHERE a.RSOC = ? AND COALESCE(a.CNTAG, ' ') <> '*'
                """),
            ["a.CNNOM", "a.CNEMAI"], null, "a.CNLIG"),
        [ListeChoix.Article] = new("Choix d'un article",
            [new("Article"), new("Indice"), new("Désignation"), new("Réf. imprimée"), new("Client")],
            true, b => new($"""
                SELECT a.AARTIC, a.AINDIC, a.ADES, a.ARFIMP, c.CMODIR, CASE WHEN a.AREMPL IN ('C', 'O') THEN 1 ELSE 0 END
                FROM {b}.SPF010 a LEFT OUTER JOIN {b}.AA0003 c ON c.RSOC = a.RSOC AND c.RGEN = a.AGEN AND c.RCLI = a.ACLI
                WHERE a.RSOC = ?
                """),
            ["a.AARTIC", "a.ADES", "a.ARFIMP"], null, "a.AARTIC, a.AINDIC", NbCodes: 2, ColonneInactif: 5),
        // Adresses du client (A500F) : d'envoi de l'ARC (ALEARC = O) ou de livraison (ALCONS = O)
        [ListeChoix.AdresseArc] = new("Choix d'une adresse d'envoi de l'ARC", ColonnesAdresse, false, b => new(SqlAdresse(b, "ALEARC")),
            ["ALRS", "ALVILL", "ALPOST"], "ALNLIG", "ALNLIG"),
        [ListeChoix.AdresseLivraison] = new("Choix d'une adresse de livraison", ColonnesAdresse, false, b => new(SqlAdresse(b, "ALCONS")),
            ["ALRS", "ALVILL", "ALPOST"], "ALNLIG", "ALNLIG"),
    };

    private static string SqlAdresse(string b, string zoneOui) =>
        $"SELECT ALNLIG, ALRS, ALRUE1, ALPOST, ALVILL, ALPAY FROM {b}.A500F WHERE RSOC = ? AND ALTAG <> '*' AND {zoneOui} = 'O'";

    private static bool EstAdresse(ListeChoix liste) => liste is ListeChoix.AdresseArc or ListeChoix.AdresseLivraison;

    // « 411100 376 » → compte général et compte client
    private static (int General, int Client)? Client(string? parent) =>
        (parent ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var gen, var cli]
        && int.TryParse(gen, out var g) && int.TryParse(cli, out var c) ? (g, c) : null;

    public async Task<ResultatChoix> RechercherAsync(ListeChoix liste, string? recherche, string? parent = null, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var d = Definitions[liste];
        var mots = (recherche ?? "").ToUpperInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(m => m.Replace("%", "").Replace("_", ""))
            .Where(m => m.Length > 0 && m != "*")
            .ToList();

        if (d.RechercheObligatoire && mots.Count == 0)
            return new(d.Titre, d.Colonnes, [], true, false, "Saisissez un ou plusieurs mots puis cliquez sur Rechercher.");
        if (d.ZoneParent is not null && d.ParentNumerique && !int.TryParse(parent, out _))
            return new(d.Titre, d.Colonnes, [], d.RechercheObligatoire, false,
                "Renseignez d'abord le fournisseur : les opérations de sous-traitance dépendent du fournisseur.");
        if (EstAdresse(liste) && Client(parent) is null)
            return new(d.Titre, d.Colonnes, [], false, false, "Renseignez d'abord le client : les adresses sont celles du client.");

        var b = BaseDb2.Bibliotheque(config);
        var requete = d.Sql(b);
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var cmd = cnx.CreateCommand();
        var sql = new StringBuilder(requete.Select);
        if (requete.AvecSociete) cmd.Parameters.Valeur(u.Societe);

        // Liste dépendante : sous-catégories d'une catégorie, sous-sortes d'une sorte, opérations d'une section…
        if (d.ZoneParent is not null && !string.IsNullOrWhiteSpace(parent))
        {
            sql.Append($" AND {d.ZoneParent} = ?");
            cmd.Parameters.Valeur(d.ParentNumerique ? int.Parse(parent) : parent.Trim().ToUpperInvariant());
        }
        // Articles d'un client : compte général et compte client (« 411100 376 ») ; sans client, tous les articles
        if ((liste is ListeChoix.Article or ListeChoix.Devis or ListeChoix.Contact or ListeChoix.OutilForme || EstAdresse(liste))
            && Client(parent) is var (compteGeneral, compteClient))
        {
            sql.Append(liste switch
            {
                ListeChoix.Article => " AND a.AGEN = ? AND a.ACLI = ?",
                ListeChoix.OutilForme => " AND (a.OCLI = 0 OR a.OGEN = ? AND a.OCLI = ?)",
                ListeChoix.Devis or ListeChoix.Contact => " AND a.RGEN = ? AND a.RCLI = ?",
                _ => " AND RGEN = ? AND RCLI = ?",
            });
            cmd.Parameters.Valeur(compteGeneral);
            cmd.Parameters.Valeur(compteClient);
        }
        // Opérations d'une section : D100F (comme FEN_RechercheOperations)
        if (liste == ListeChoix.Operation && !string.IsNullOrWhiteSpace(parent))
        {
            sql.Append($" AND b.ROPE IN (SELECT ROPE FROM {b}.D100F WHERE RSOC = b.RSOC AND RSECT = ?)");
            cmd.Parameters.Valeur(parent.Trim().ToUpperInvariant());
        }

        foreach (var mot in mots)
        {
            var debut = mot.EndsWith('*');
            var texte = mot.TrimEnd('*');
            var conditions = d.ZonesRecherche.Select(z => $"UPPER({z}) LIKE ?").ToList();
            var valeurs = d.ZonesRecherche.Select(_ => (object)(debut ? $"{texte}%" : $"%{texte}%")).ToList();
            if (d.ZoneNumero is not null && long.TryParse(texte, out var n))
            {
                conditions.Add($"{d.ZoneNumero} = ?");
                valeurs.Add(n);
            }
            sql.Append(" AND (").Append(string.Join(" OR ", conditions)).Append(')');
            foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        }
        sql.Append($" ORDER BY {d.Tri} FETCH FIRST {Maximum + 1} ROWS ONLY");
        cmd.CommandText = sql.ToString();

        var lignes = new List<LigneChoix>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var nbColonnes = d.Colonnes.Length;
        while (await rd.ReadAsync(ct))
        {
            var valeurs = new string[nbColonnes];
            for (var i = 0; i < nbColonnes; i++) valeurs[i] = Formater(rd, i);
            var inactif = d.ColonneInactif is { } ci && rd.Entier(ci) != 0;
            lignes.Add(new LigneChoix(valeurs.Take(d.NbCodes).ToArray(), valeurs, inactif));
        }
        var tronque = lignes.Count > Maximum;
        if (tronque) lignes.RemoveAt(Maximum);
        return new(d.Titre, d.Colonnes, lignes, d.RechercheObligatoire, tronque,
            lignes.Count == 0 ? "Aucune ligne ne correspond." : null);
    }

    // Nombres sans zéros inutiles (« 80 » et non « 80.000 »), textes sans les blancs AS400
    private static string Formater(DbDataReader rd, int i)
    {
        if (rd.IsDBNull(i)) return "";
        var v = rd.GetValue(i);
        return v is decimal d ? d.ToString("0.###", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"))
            : Convert.ToString(v)?.Trim() ?? "";
    }
}

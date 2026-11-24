using System.Globalization;
using System.Text;
using NetPrint.Modules.Facturation.Donnees;

namespace NetPrint.Modules.Facturation.Services;

// Références de la société pour le fichier Sage : n° de tiers Sage des clients (AA0003.CTIERS, sinon CTELEX, par compte général +
// auxiliaire), nom des représentants (B000F.INOM), code taxe Sage des codes TVA (FCTVA.TVA03), n° de règlement Sage des modes de
// règlement (FRGEQU.RQ003) ; tous de la société de facturation, comme FAC216 ; Taux : taux des codes TVA (FAC025), pour Sage 500
internal sealed record ReferencesSage(IReadOnlyDictionary<CompteComptable, string> Tiers, IReadOnlyDictionary<int, string> Representants,
    IReadOnlyDictionary<string, string> CodesTaxe, IReadOnlyDictionary<string, int> Reglements,
    IReadOnlyDictionary<string, TauxTvaDate>? Taux = null);

// =====================================================================
// Fichier d'import des écritures dans Sage Ligne 100 version 14 (reprise de FAC216, FAC010.PTYPEC = 10, société 55) : texte
// Windows-1252, fins de ligne CR LF ; en-tête « #FLG 000 », « #VER 14 », « #DEV EUR », puis un bloc « #MECG » par écriture (une
// valeur par ligne, dans l'ordre fixé par Sage) suivi de « #MIVA » et du représentant, et « #FIN ».
//   - Journal : celui de FAC010, PJALV pour une facture, PJALA pour un avoir (David, 24/11 : FAC216 écrivait PJALV pour les deux) ;
//   - dates JJMMAA ; montants positifs « 000000000123,45 » ; sens 0 = débit, 1 = crédit ;
//   - tiers : compte 41… avec auxiliaire : n° de tiers Sage du client (auxiliaire sur 7 chiffres s'il n'est pas trouvé) ; compte
//     43… : auxiliaire sans les zéros de tête ; autres comptes : vide.
// Corrigé par rapport au RPG : représentant inconnu = ligne vide (FAC216 réécrivait « #MIVA ») ; FAC216 forçait 410000 en 411000
// pour la seule société 2 (pas repris) ; centralisation (PCENT = O) pas reprise, comme pour le sas.
// =====================================================================
internal static class FichierSage
{
    public const int Type = 10;

    static FichierSage() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static Encoding Encodage => Encoding.GetEncoding(1252);

    // Nom du fichier : nom court de la société (AA0007.SNOMC) + « Ventes-JJMMAA-hhmmss.TXT », comme FAC216
    public static string Nom(string nomCourt, DateTime maintenant) => $"{nomCourt.Trim()}Ventes-{maintenant:ddMMyy}-{maintenant:HHmmss}.TXT";

    public static byte[] Generer(IEnumerable<PieceAEcrire> pieces, ReferencesSage r) =>
        Encodage.GetBytes(Contenu(pieces, r));

    public static string Contenu(IEnumerable<PieceAEcrire> pieces, ReferencesSage r)
    {
        var sb = new StringBuilder();
        // Une valeur par ligne : un saut de ligne dans une donnée décalerait tous les champs suivants
        void L(string valeur) => sb.Append(valeur.ReplaceLineEndings(" ").Trim()).Append("\r\n");
        L("#FLG 000");
        L("#VER 14");
        L("#DEV EUR");
        foreach (var p in pieces)
        {
            var (f, e) = (p.Facture, p.Piece);
            foreach (var l in e.Ecritures)
            {
                L("#MECG");
                L(e.Journal);                                        // code journal
                L(Date(e.Date));                                     // date
                L(Date(e.Date));                                     // date de saisie
                L(e.Piece);                                          // pièce
                L(e.Piece);                                          // n° de facture
                L("");                                               // pièce de trésorerie
                L(l.Compte.General.ToString("D6"));                  // compte général
                L("");                                               // compte général de contrepartie
                L(Tiers(l.Compte, r));                               // compte tiers
                L("");                                               // compte tiers de contrepartie
                L(e.Libelle);                                        // intitulé
                L(r.Reglements.TryGetValue(f.Reglement.Trim(), out var reglement) ? reglement.ToString() : "0");
                L(Date(e.Echeance));                                 // date d'échéance
                L(Zero14);                                           // parité
                L(Zero14);                                           // quantité
                L("0");                                              // n° de devise
                L(l.Sens == 'C' ? "1" : "0");                        // sens
                L(Montant(l.Montant));                               // montant
                L("");                                               // n° de lettrage montant
                L("");                                               // n° de lettrage devise
                L("");                                               // n° de pointage
                L("0");                                              // nombre de rappels
                L("0");                                              // type à-nouveau
                L("0");                                              // type de révision
                L(Montant(l.Montant));                               // montant devise
                L(l.CodeTva.Trim() is { Length: > 0 } tva && r.CodesTaxe.TryGetValue(tva, out var taxe) ? taxe : "");
                L("0");                                              // norme
                L("0");                                              // provenance
                L("0");                                              // type de pénalité
                L("");                                               // date de pénalité
                L("");                                               // date de relance
                L("");                                               // date de rapprochement
                L("");                                               // référence
                L("0");                                              // statut du règlement
                L(Zero14);                                           // montant réglé
                L("");                                               // date du dernier règlement
                L("");                                               // date d'opération
                L("#MIVA");
                L(r.Representants.GetValueOrDefault(f.Representant, ""));
            }
        }
        L("#FIN");
        return sb.ToString();
    }

    private const string Zero14 = "00000000000000";

    private static string Date(DateOnly d) => d.ToString("ddMMyy", CultureInfo.InvariantCulture);

    // 12 chiffres, virgule, 2 décimales (FAC216 : %editc de 14,2 découpé)
    public static string Montant(decimal m) =>
        ((long)Math.Round(Math.Abs(m) * 100, MidpointRounding.AwayFromZero)).ToString("D14", CultureInfo.InvariantCulture).Insert(12, ",");

    // Compte client (41…) avec auxiliaire : son n° de tiers Sage est lu dans AA0003
    public static bool CompteClient(CompteComptable c) => c.Auxiliaire != 0 && Racine(c) == "41";

    private static string Racine(CompteComptable c) => c.General.ToString(CultureInfo.InvariantCulture) is { Length: >= 2 } g ? g[..2] : "";

    public static string Tiers(CompteComptable c, ReferencesSage r)
    {
        if (CompteClient(c)) return r.Tiers.TryGetValue(c, out var tiers) ? tiers : c.Auxiliaire.ToString("D7");
        return Racine(c) == "43" && c.Auxiliaire != 0 ? c.Auxiliaire.ToString() : "";
    }
}

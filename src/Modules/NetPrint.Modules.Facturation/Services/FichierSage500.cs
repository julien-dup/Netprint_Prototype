using System.Globalization;
using System.Text;
using NetPrint.Modules.Facturation.Donnees;

namespace NetPrint.Modules.Facturation.Services;

// Taux d'un code TVA (FAC025) : CTXTVA, et CTTVA2 à partir du CTDAT2 (AAAAMMJJ) s'il est renseigné
internal sealed record TauxTvaDate(decimal Taux, decimal Taux2, int Depuis2)
{
    public decimal Au(DateOnly date) => Taux2 != 0 && date.Year * 10000 + date.Month * 100 + date.Day >= Depuis2 ? Taux2 : Taux;
}

// Client du fichier des clients Sage 500 (FAC217CLI) : fiche AA0003 du compte, nom du représentant (B000F.INOM), libellé du pays
// (table PY d'AA00081), n° de règlement Sage du mode de règlement (FRGEQU.RQ003, null s'il n'y est pas)
internal sealed record ClientSage500(CompteComptable Compte, string Tiers, string Telex, string Nom, string FormeJuridique, string Ape,
    string Intracom, string Siren, string Siret, string Pays, string LibellePays, string Rue1, string Rue2, string CodePostal, string Ville,
    string Telephone, string Telecopie, string Email, int Banque, int Guichet, string NumeroCompte, int CleRib, string Domiciliation,
    string ModeReglement, int? ReglementSage, int Representant, string NomRepresentant, decimal Encours);

// =====================================================================
// Fichiers d'import dans Sage ligne 500 (FAC010.PTYPEC = 18 ; reprise de FAC217 et FAC217CLI, écrits par David en 2017, utilisés par
// plusieurs clients) : texte Windows-1252, un champ suivi de « ; » (aussi le dernier), sans en-tête.
//   - Écritures (FAC217, « <nom court>Ventes-JJMMAA-hhmmss.csv ») : une ligne par écriture, CR LF : société comptable PCRITB (8
//     chiffres), journal, date, date de saisie (JJMMAA), n° de pièce, « EUR », compte général (6 chiffres, suivi de « N » pour toutes
//     les écritures autres que le client d'une pièce dont le client est le compte 411003), « X » pour un compte 41 / 43 sinon « G »,
//     compte tiers (n° de tiers Sage du client comme le fichier Sage 100), « EUR », libellé, montant (deux fois, « 1234,56 »), sens
//     D / C, code taxe Sage (FCTVA), taux de TVA du code de la ligne à la date de la pièce (FAC025), deux champs vides, n° de
//     règlement Sage (FRGEQU, sinon le mode de règlement), échéance (JJMMAA), représentant (3 chiffres) et son nom.
//   - Clients (FAC217CLI, « <nom court>Clients-JJMMAA-hhmmss.csv ») : une ligne par compte des écritures dont la fiche AA0003 a un
//     n° de tiers Sage (CTIERS, sinon CTELEX), LF : 70 champs dans l'ordre de FAC217CLI (identité, adresse, téléphone, banque,
//     règlement, représentant, encours CSFAFC × 1 000).
// Écarts (David, 24/11) : journal de chaque pièce, PJALV pour une facture et PJALA pour un avoir (FAC217 écrivait PJALV pour les
// deux). Corrigé par rapport au RPG : « ; » d'une donnée remplacé par « , » (il décalait les champs suivants) ; représentant
// inconnu = nom vide (FAC217CLI gardait celui du client précédent) ; code pays sans ses blancs avant le tiret (« BE-… » et non
// « BE -… ») ; « #FIN » ni dans un fichier ni dans l'autre (FAC217CLI le préparait sans jamais l'écrire). Comme le RPG :
// centralisation (PCENT = O) non reprise ; le fichier est téléchargé au lieu d'être déposé dans /Home/NetPrint/SAGE.
// =====================================================================
internal static class FichierSage500
{
    public const int Type = 18;

    // Compte client spécial : les autres écritures de ses pièces ont leur compte général suffixé de « N » (FAC217 *IN14)
    private const int ClientSuffixeN = 411003;

    static FichierSage500() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static Encoding Encodage => Encoding.GetEncoding(1252);

    public static string NomEcritures(string nomCourt, DateTime maintenant) => $"{nomCourt.Trim()}Ventes-{maintenant:ddMMyy}-{maintenant:HHmmss}.csv";

    public static string NomClients(string nomCourt, DateTime maintenant) => $"{nomCourt.Trim()}Clients-{maintenant:ddMMyy}-{maintenant:HHmmss}.csv";

    public static byte[] Ecritures(IEnumerable<PieceAEcrire> pieces, int societeComptable, ReferencesSage r) =>
        Encodage.GetBytes(ContenuEcritures(pieces, societeComptable, r));

    public static byte[] Clients(IEnumerable<ClientSage500> clients) => Encodage.GetBytes(ContenuClients(clients));

    public static string ContenuEcritures(IEnumerable<PieceAEcrire> pieces, int societeComptable, ReferencesSage r)
    {
        var sb = new StringBuilder();
        foreach (var p in pieces)
        {
            var (f, e) = (p.Facture, p.Piece);
            var suffixeN = e.Ecritures.Count > 0 && e.Ecritures[0].Compte.General == ClientSuffixeN;
            foreach (var l in e.Ecritures)
            {
                var racine = Racine(l.Compte);
                var codeTva = l.CodeTva.Trim();
                Ligne(sb, "\r\n",
                    societeComptable.ToString("D8", CultureInfo.InvariantCulture),
                    e.Journal,
                    Date(e.Date),
                    Date(e.Date),
                    e.Piece,
                    "EUR",
                    l.Compte.General.ToString("D6", CultureInfo.InvariantCulture) + (suffixeN && l.Compte.General != ClientSuffixeN ? "N" : ""),
                    racine is "41" or "43" ? "X" : "G",
                    FichierSage.Tiers(l.Compte, r),
                    "EUR",
                    e.Libelle,
                    Montant(l.Montant),
                    Montant(l.Montant),
                    l.Sens.ToString(),
                    codeTva.Length > 0 && r.CodesTaxe.TryGetValue(codeTva, out var taxe) ? taxe : "",
                    codeTva.Length == 0 ? "" : Montant(r.Taux?.GetValueOrDefault(codeTva)?.Au(e.Date) ?? 0),
                    "",
                    "",
                    r.Reglements.TryGetValue(f.Reglement.Trim(), out var reglement) ? reglement.ToString("D2", CultureInfo.InvariantCulture) : f.Reglement,
                    Date(e.Echeance),
                    f.Representant.ToString("D3", CultureInfo.InvariantCulture),
                    r.Representants.GetValueOrDefault(f.Representant, ""));
            }
        }
        return sb.ToString();
    }

    public static string ContenuClients(IEnumerable<ClientSage500> clients)
    {
        var sb = new StringBuilder();
        foreach (var c in clients)
        {
            var tiers = c.Tiers.Trim() is { Length: > 0 } t ? t : c.Telex.Trim();
            var pays = c.Pays.Trim() is { Length: > 0 } code ? $"{code}-{c.LibellePays.Trim()}" : "FR-France";
            var (codePostal, ville) = CodePostal(c.CodePostal, c.Ville);
            var nom = c.Nom.Trim();
            string[] banque = c.Banque != 0 && c.Guichet != 0 && c.NumeroCompte.Trim().Length > 0
                ? [c.Banque.ToString("D5", CultureInfo.InvariantCulture), c.Domiciliation, $"{c.Banque}{c.Guichet}", c.Domiciliation, "",
                   c.Domiciliation, c.NumeroCompte, c.CleRib.ToString("D2", CultureInfo.InvariantCulture), ""]
                : [.. Enumerable.Repeat("", 9)];
            string[] champs =
            [
                tiers, nom, nom, c.FormeJuridique, c.Ape, "", "", c.Intracom, (c.Siren.PadRight(9) + c.Siret.PadRight(5)).Trim(), "0",
                "", "", "", "", "",
                pays, "", "001", nom, "Oui", "", "",
                c.Rue1, c.Rue2, "", codePostal, ville, "", pays,
                Telephone(c.Telephone), "", Telephone(c.Telecopie), c.Email, "FR",
                .. Enumerable.Repeat("", 13),
                .. banque,
                "", "", "",
                c.ReglementSage is { } rq ? rq.ToString("D2", CultureInfo.InvariantCulture) : c.ModeReglement,
                "", "", "",
                $"{c.Representant}-{c.NomRepresentant.Trim()}",
                "", "", "",
                tiers,
                c.Compte.General.ToString(CultureInfo.InvariantCulture),
                ((long)Math.Abs(c.Encours * 1000)).ToString("D14", CultureInfo.InvariantCulture),
            ];
            Ligne(sb, "\n", champs);
        }
        return sb.ToString();
    }

    // Un champ = valeur sans blancs autour, suivie de « ; » ; un « ; » ou un saut de ligne de la donnée décalerait la suite
    private static void Ligne(StringBuilder sb, string fin, params string[] champs)
    {
        foreach (var c in champs) sb.Append(c.ReplaceLineEndings(" ").Replace(';', ',').Trim()).Append(';');
        sb.Append(fin);
    }

    private static string Racine(CompteComptable c) => c.General.ToString(CultureInfo.InvariantCulture) is { Length: >= 2 } g ? g[..2] : "";

    private static string Date(DateOnly d) => d.ToString("ddMMyy", CultureInfo.InvariantCulture);

    // %editc 'L' avec DECEDIT('0,') : sans séparateur de milliers, virgule décimale, 2 décimales (« 0,00 » pour zéro)
    public static string Montant(decimal m) => Math.Abs(m).ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',');

    // £CP de FAC217CLI : au-delà de 5 caractères, la fin du code postal passe devant la ville (cedex…) ; un code postal qui ne commence
    // pas par 5 chiffres passe entièrement devant la ville
    public static (string CodePostal, string Ville) CodePostal(string codePostal, string ville)
    {
        var cp = codePostal.Trim().PadRight(10);
        var v = ville.Trim();
        var numerique = cp[..5].All(char.IsAsciiDigit);
        if (cp[5..].Trim() is { Length: > 0 } suite)
        {
            v = $"{suite} {v}".Trim();
            cp = cp[..5];
        }
        if (!numerique)
        {
            v = $"{cp.Trim()} {v}".Trim();
            cp = "";
        }
        return (cp.Trim(), v);
    }

    // £TEL de FAC217CLI : chiffres et blancs seulement
    public static string Telephone(string numero) => new string([.. numero.Where(ch => char.IsAsciiDigit(ch) || ch == ' ')]).Trim();
}

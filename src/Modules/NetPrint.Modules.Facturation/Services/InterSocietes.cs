using System.Globalization;
using System.Text;
using NetPrint.Modules.Facturation.Donnees;

namespace NetPrint.Modules.Facturation.Services;

// Client facturé déclaré société du groupe (FACCI1, par société vendeuse + compte client) : société acheteuse, compte fournisseur
// chez elle, journal et mode de règlement de ses achats, destinataires des fichiers (FEMAIL1, FEMAIL2)
internal sealed record ClientInterSocietes(int SocieteAcheteuse, CompteComptable Fournisseur, string Journal, string Mode, string Destinataire,
    string Copie);

// Paramètres inter-sociétés de la société vendeuse : clients du groupe (FACCI1), compte de charge chez l'acheteuse de chaque compte
// de vente ou de TVA (FACCI2 : compte de la vente + société acheteuse), raison sociale du vendeur (AA0007.SRS, libellé des achats)
internal sealed record ParametresInterSocietes(IReadOnlyDictionary<CompteComptable, ClientInterSocietes> Clients,
    IReadOnlyDictionary<(CompteComptable Vente, int Acheteuse), CompteComptable> Charges, string RaisonSociale)
{
    public static readonly ParametresInterSocietes Aucun = new(new Dictionary<CompteComptable, ClientInterSocietes>(),
        new Dictionary<(CompteComptable, int), CompteComptable>(), "");

    public ClientInterSocietes? Client(PieceComptable p) => Clients.GetValueOrDefault(p.Client);
}

// Ligne d'achat chez la société acheteuse, au format du sas ANA230 (colonnes non listées : blanc ou 0, comme FAC450)
internal sealed record LigneAchat(int Societe, DateOnly Date, string Journal, int Ligne, string Piece, CompteComptable Compte, string Libelle,
    decimal Montant, char Sens, DateOnly Echeance, CompteComptable Contrepartie, string Mode, string CodeTva, long NumeroInterne);

// =====================================================================
// Factures inter-sociétés (reprise de FAC450 / FAC450CLP, comptabilité intégrée PTYPEC 15) : quand le client facturé est une
// société du groupe (FACCI1), sa comptabilisation d'achat est préparée et lui est transmise par fichiers : écritures d'achat au
// format du sas ANA230 (CSV de CPYTOIMPF : « ; », virgule décimale, CR LF) et PDF des factures, dans un message à envoyer depuis
// la messagerie de l'utilisateur (.eml « non envoyé », un par société acheteuse et compte fournisseur). Jamais d'écriture
// directe chez l'acheteuse : sa comptabilité peut être sur un autre serveur (David, 03/11).
// Écritures (FAC450 SPANA230) : chaque écriture de la vente, sens inversé, folio ACH, société acheteuse, même pièce, date et n°
// interne que la vente ; client ⇒ compte fournisseur FACCI1 (sans contrepartie) ; autres ⇒ compte de charge FACCI2 du compte de
// vente, contrepartie le fournisseur ; libellé : 4 premiers caractères de celui de la vente + raison sociale du vendeur ; journal
// FJALA coupé à 2 caractères comme FAC450 (FACCI1 a des journaux de 3 caractères, ex. « SFK »), mode FMODE.
// Corrigé par rapport au RPG : compte de charge absent de FACCI2 ⇒ anomalie qui empêche la comptabilisation (FAC450 écrivait le
// compte 0, A15) ; plusieurs fournisseurs pour une même acheteuse : un fichier chacun (FAC450 recréait le même ANA230<soc> et
// perdait le précédent) ; ligne 1 = fournisseur, puis les autres dans l'ordre. Pas repris : dépôt FTP (FIP, FAC451).
// =====================================================================
internal static class InterSocietes
{
    public static List<string> Anomalies(PieceComptable p, ParametresInterSocietes parametres)
    {
        if (parametres.Client(p) is not { } c) return [];
        var anomalies = new List<string>();
        if (c.Fournisseur.General == 0)
            anomalies.Add($"Inter-sociétés : pas de compte fournisseur chez la société {c.SocieteAcheteuse} (FACCI1).");
        if (c.Journal.Length == 0) anomalies.Add($"Inter-sociétés : pas de journal d'achat pour la société {c.SocieteAcheteuse} (FACCI1).");
        anomalies.AddRange(p.Ecritures.Where(e => e.Nature != NatureEcriture.Client && !parametres.Charges.ContainsKey((e.Compte, c.SocieteAcheteuse)))
            .Select(e => e.Compte).Distinct()
            .Select(compte => $"Inter-sociétés : pas de compte d'achat chez la société {c.SocieteAcheteuse} pour le compte {compte} (FACCI2)."));
        return anomalies;
    }

    public static List<LigneAchat> Lignes(PieceComptable p, long numeroInterne, ClientInterSocietes c, ParametresInterSocietes parametres)
    {
        var journal = c.Journal.Length > 2 ? c.Journal[..2] : c.Journal;
        var libelle = (p.Libelle.Length > 4 ? p.Libelle[..4] : p.Libelle) + parametres.RaisonSociale.Trim();
        if (libelle.Length > 25) libelle = libelle[..25];
        var lignes = new List<LigneAchat>();
        LigneAchat Ligne(EcritureComptable e, CompteComptable compte, CompteComptable contrepartie) => new(c.SocieteAcheteuse, p.Date, journal,
            lignes.Count + 1, p.Piece, compte, libelle, e.Montant, e.Sens == 'D' ? 'C' : 'D', p.Echeance, contrepartie, c.Mode, e.CodeTva, numeroInterne);
        foreach (var e in p.Ecritures.Where(e => e.Nature == NatureEcriture.Client)) lignes.Add(Ligne(e, c.Fournisseur, default));
        foreach (var e in p.Ecritures.Where(e => e.Nature != NatureEcriture.Client))
            lignes.Add(Ligne(e, parametres.Charges[(e.Compte, c.SocieteAcheteuse)], c.Fournisseur));
        return lignes;
    }

    // CSV de CPYTOIMPF d'ANA230 (FAC450CLP), vérifié sur un fichier réel (ana2300008GOUZY-2026-100196-100216.csv, 03/11) : les
    // 60 colonnes dans l'ordre du fichier, « ; », colonnes à largeur fixe : texte complété de blancs à sa longueur, nombre cadré à
    // gauche sur sa précision + 2 (signe et virgule), décimales avec virgule et sans zéro avant elle (« ,00 », « 769,20 ») ; CR LF,
    // Windows-1252. RWS = « AC » (« FAC » de FAC212 cadré à droite sur 2 caractères par FAC450).
    public static byte[] Csv(IEnumerable<LigneAchat> lignes) => FichierSage.Encodage.GetBytes(Texte(lignes));

    // Colonnes d'ANA230 : texte (longueur) ou nombre (précision, décimales)
    private static readonly (bool Texte, int Longueur, int Decimales)[] Colonnes =
    [
        N(4), N(4), N(2), T(1), T(3), T(2), N(5), N(5), N(2), N(6), N(7), T(8), N(6), N(7), T(25), N(11, 2), N(11, 2), T(1), N(5), N(8),
        T(2), T(3), T(8), N(8), N(6), N(7), N(2), T(2), T(1), N(3), T(3), N(7, 5), T(1), T(3), N(9, 2), N(9, 2), T(1), T(1), T(1), N(7),
        T(8), N(2), T(2), N(12), N(5), N(5), T(11), N(2), T(30), T(15), T(1), T(1), T(1), T(1), T(1), T(1), N(11, 2), T(1), T(11), T(34),
    ];

    private static (bool, int, int) T(int longueur) => (true, longueur, 0);
    private static (bool, int, int) N(int precision, int decimales = 0) => (false, precision, decimales);

    public static string Texte(IEnumerable<LigneAchat> lignes)
    {
        var sb = new StringBuilder();
        foreach (var l in lignes)
        {
            object[] valeurs =
            [
                l.Societe, l.Date.Year, l.Date.Month, "", "ACH", l.Journal, l.Ligne, l.Ligne, l.Date.Day, 0, 0, l.Piece,
                l.Compte.General, l.Compte.Auxiliaire, l.Libelle, 0m, 0m, l.Sens.ToString(), 0, l.Echeance.Year * 10000 + l.Echeance.Month * 100 + l.Echeance.Day, "", "", "",
                l.Date.Day * 1000000 + l.Date.Month * 10000 + l.Date.Year, l.Contrepartie.General, l.Contrepartie.Auxiliaire, 0, l.Mode, "N",
                0, "", 0m, "", "", 0m, 0m, l.CodeTva, "", "", 0, "", 0, "AC", l.NumeroInterne, 0, 0, "", 0, "", "", "", "", "", "",
                "", "", l.Montant, "E", "", "",
            ];
            sb.Append(string.Join(";", valeurs.Select((v, i) => Valeur(v, Colonnes[i])))).Append("\r\n");
        }
        return sb.ToString();
    }

    private static string Valeur(object v, (bool Texte, int Longueur, int Decimales) c)
    {
        if (c.Texte)
        {
            var s = ((string)v).ReplaceLineEndings(" ").Replace(';', ',');
            return s.Length > c.Longueur ? s[..c.Longueur] : s.PadRight(c.Longueur);
        }
        var n = Convert.ToDecimal(v, CultureInfo.InvariantCulture);
        var texte = c.Decimales == 0
            ? n.ToString("0", CultureInfo.InvariantCulture)
            : n.ToString("#." + new string('0', c.Decimales), CultureInfo.InvariantCulture).Replace('.', ',');
        return texte.PadRight(c.Longueur + 2);
    }
}

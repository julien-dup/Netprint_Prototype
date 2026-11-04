namespace NetPrint.Modules.Facturation.Services;

// Compte comptable : général et auxiliaire (0 = sans auxiliaire)
internal readonly record struct CompteComptable(int General, int Auxiliaire)
{
    public override string ToString() => Auxiliaire == 0 ? $"{General}" : $"{General} {Auxiliaire}";
}

// En-tête de la facture (FAC080) et comptes trouvés pour elle :
//   Client : client facturé (FDGENF / FDCLIF, ou le donneur d'ordre) ; Nom : nom figé FDNOM, sinon AA0003.CNOM ;
//   Ht, PortTaxable, PortExonere, Escompte, Tva : FDMTN, FDPOT, FDPOE, FDMES, FDTVA (positifs, même pour un avoir) ;
//   CompteTva / CodeTva : FAC030 (enseigne + code vente FDVEN) et FAC020 du code vente (TVA du HT) ;
//   CompteEscompte : FAC030 « ES » / « ** »
internal sealed record EnteteEcritures(int Numero, DateOnly Date, bool Avoir, CompteComptable Client, string Nom, decimal Ht, decimal PortTaxable,
    decimal PortExonere, decimal Escompte, decimal Tva, DateOnly Echeance, string Reglement, string Releve, int Representant,
    CompteComptable? CompteTva, string CodeTva, CompteComptable? CompteEscompte);

// Ligne FAC100 : Element FGNEL, CodeLigne FGCDL, Type FAC020.LTYPE ("" si le code est absent de FAC020), CodeTva FAC020.LTVA ;
// CompteArticle : SPF010.ACPVTE, sinon SPF016.ACCVTE (0 si aucun) ; CompteCodeVente : FAC030 (enseigne + code ligne, catégorie de
// l'élément, sinon « ** »), avec son compte de TVA (TVA du port) ; TauxTva : taux daté du code TVA de la ligne
internal sealed record LigneEcritures(int Element, string CodeLigne, string Type, string CodeTva, decimal Montant, int CompteArticle,
    CompteComptable? CompteCodeVente, CompteComptable? CompteTvaCodeVente, decimal TauxTva);

// Paramètres de comptabilisation de la société (FAC010) : journaux PJALV / PJALA, préfixe de l'année au n° de pièce PPREFX
internal sealed record ParametresComptabilisation(string JournalVentes, string JournalAvoirs, bool PrefixeAnnee);

internal enum NatureEcriture { Client, Ventes, Port, Autre, Tva, Escompte }

// Écriture d'une pièce ; CodeTva : code TVA des ventes, du port et des autres lignes (FAC020.LTVA), blanc pour le client, la TVA et
// l'escompte (comme le sas ANA230)
internal sealed record EcritureComptable(NatureEcriture Nature, CompteComptable Compte, char Sens, decimal Montant, string CodeTva);

internal sealed record PieceComptable(int Numero, DateOnly Date, bool Avoir, string Journal, string Piece, string Libelle, DateOnly Echeance,
    CompteComptable Client, IReadOnlyList<EcritureComptable> Ecritures, IReadOnlyList<string> Anomalies)
{
    public decimal Debit => Ecritures.Where(e => e.Sens == 'D').Sum(e => e.Montant);
    public decimal Credit => Ecritures.Where(e => e.Sens == 'C').Sum(e => e.Montant);
    public bool Comptabilisable => Anomalies.Count == 0;
}

// =====================================================================
// Écritures comptables d'une facture de vente (reprise de FAC212, fiche docs/facturation/fiches/Comptabilisation.md § 3.1), sans
// base. Facture : client au débit, escompte au débit, ventes, port et TVA au crédit ; avoir : sens inversés.
//   - Ventes et remises cumulées par compte (compte de l'article, sinon du code ligne × catégorie de l'élément, sinon « ** ») ;
//     une remise s'impute sur le compte de la dernière vente de son élément ; port et autres lignes : une écriture chacune.
//   - TVA du port : port taxable × taux de la ligne de port (compte de TVA de son code ligne) ; TVA du HT : le reste de la TVA de
//     la facture, au compte de TVA du code vente. Les ventes sont à un seul taux ; seul un port taxable peut avoir un autre taux
//     (décision du 03/11).
//   - Client : TTC de la facture (HT + ports − escompte + TVA enregistrée).
// Corrigé par rapport au RPG : la TVA écrite est celle de la facture (un écart d'arrondi est reporté sur la TVA du HT, la pièce
// reste équilibrée) ; une ligne sans compte, un code ligne inconnu ou une remise sans vente ne sont plus ignorés en silence :
// la pièce porte une anomalie et n'est pas comptabilisable (de même pour un compte à 0) ; un montant négatif passe dans l'autre
// sens.
// =====================================================================
internal static class EcrituresFacture
{
    public static PieceComptable Calculer(EnteteEcritures f, IReadOnlyList<LigneEcritures> lignes, ParametresComptabilisation p)
    {
        var produit = f.Avoir ? 'D' : 'C';
        var client = f.Avoir ? 'C' : 'D';
        var ecritures = new List<EcritureComptable>();
        var anomalies = new List<string>();

        if (f.Escompte != 0)
        {
            if (f.CompteEscompte is { General: > 0 } e) ecritures.Add(Signe(NatureEcriture.Escompte, e, client, f.Escompte, ""));
            else anomalies.Add("Pas de compte d'escompte (code vente « ES », catégorie « ** »).");
        }

        // Ventes et remises cumulées par compte, dans l'ordre de première apparition ; port et autres lignes à part
        var ventes = new Dictionary<CompteComptable, decimal>();
        var autres = new List<EcritureComptable>();
        CompteComptable? comptePort = null;
        decimal tauxPort = 0;
        foreach (var element in lignes.GroupBy(l => l.Element))
        {
            CompteComptable? derniereVente = null;
            foreach (var l in element)
            {
                if (l.Type == "T" || l.CodeLigne == "9") continue;   // texte
                if (l.Type == "")
                {
                    anomalies.Add($"Code ligne « {l.CodeLigne} » inconnu (FAC020) : ligne de {l.Montant:N2} sans compte.");
                    continue;
                }
                CompteComptable? compte = l.CompteArticle > 0 ? new CompteComptable(l.CompteArticle, 0)
                    : l.CompteCodeVente is { General: > 0 } c ? c : null;
                switch (l.Type)
                {
                    case "V":
                        if (compte is not { } v) { anomalies.Add($"Pas de compte de vente pour le code ligne « {l.CodeLigne} » (FAC030)."); break; }
                        derniereVente = v;
                        ventes[v] = ventes.GetValueOrDefault(v) + l.Montant;
                        break;
                    case "R":
                        if (derniereVente is not { } r) { anomalies.Add($"Remise de {l.Montant:N2} sans ligne de vente avant elle dans son élément."); break; }
                        ventes[r] = ventes.GetValueOrDefault(r) - l.Montant;
                        break;
                    default:
                        if (compte is not { } a) { anomalies.Add($"Pas de compte pour le code ligne « {l.CodeLigne} » (FAC030)."); break; }
                        if (l.Montant != 0)
                            autres.Add(Signe(l.Type is "P" or "E" ? NatureEcriture.Port : NatureEcriture.Autre, a, produit, l.Montant, l.CodeTva));
                        if (l.Type == "P") (comptePort, tauxPort) = (l.CompteTvaCodeVente, l.TauxTva);
                        break;
                }
            }
        }

        // TVA : celle de la facture ; TVA du port calculée comme FAC212, le reste sur la TVA du HT
        var tvaPort = f.PortTaxable > 0 ? Arrondi(f.PortTaxable * tauxPort / 100m) : 0m;
        var tvaHt = f.Tva - tvaPort;
        if (tvaHt != 0)
        {
            if (f.CompteTva is { General: > 0 } t) ecritures.Add(Signe(NatureEcriture.Tva, t, produit, tvaHt, ""));
            else anomalies.Add("Pas de compte de TVA pour le code vente de la facture (FAC030).");
        }
        foreach (var (compte, montant) in ventes)
            if (montant != 0) ecritures.Add(Signe(NatureEcriture.Ventes, compte, produit, montant, f.CodeTva));
        ecritures.AddRange(autres);
        if (tvaPort != 0)
        {
            if (comptePort is { General: > 0 } tp) ecritures.Add(Signe(NatureEcriture.Tva, tp, produit, tvaPort, ""));
            else anomalies.Add("Pas de compte de TVA pour le port taxable (FAC030 du code ligne du port).");
        }

        var ttc = f.Ht + f.PortTaxable + f.PortExonere - f.Escompte + f.Tva;
        ecritures.Insert(0, Signe(NatureEcriture.Client, f.Client, client, ttc, ""));
        if (f.Client.General == 0) anomalies.Add("Pas de compte client.");

        var piece = new PieceComptable(f.Numero, f.Date, f.Avoir, f.Avoir ? p.JournalAvoirs : p.JournalVentes, Piece(f, p), Libelle(f),
            f.Avoir ? f.Date : f.Echeance, f.Client, ecritures, anomalies);
        if (anomalies.Count == 0 && piece.Debit != piece.Credit)
            anomalies.Add($"Pièce déséquilibrée : débit {piece.Debit:N2}, crédit {piece.Credit:N2}.");
        return piece;
    }

    // Montant négatif (remises supérieures aux ventes d'un compte, ligne négative, TVA d'arrondi) : écrit en positif dans l'autre sens
    private static EcritureComptable Signe(NatureEcriture nature, CompteComptable compte, char sens, decimal montant, string codeTva) =>
        montant >= 0 ? new(nature, compte, sens, montant, codeTva) : new(nature, compte, sens == 'D' ? 'C' : 'D', -montant, codeTva);

    private static decimal Arrondi(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    // N° de pièce : n° de facture sur 6 chiffres, précédé des 2 derniers chiffres de l'année si FAC010.PPREFX = O
    public static string Piece(EnteteEcritures f, ParametresComptabilisation p) =>
        p.PrefixeAnnee ? $"{f.Date.Year % 100:00}{f.Numero:000000}" : $"{f.Numero:000000}";

    // Libellé : « Fac » / « Av. », puis les 21 premiers caractères du nom (25 caractères en tout)
    public static string Libelle(EnteteEcritures f)
    {
        var nom = f.Nom.Trim();
        return $"{(f.Avoir ? "Av." : "Fac")} {(nom.Length > 21 ? nom[..21] : nom)}".TrimEnd();
    }
}

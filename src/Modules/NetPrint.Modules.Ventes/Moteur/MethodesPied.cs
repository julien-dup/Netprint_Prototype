using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Lot S5f : données des méthodes de pied B et C de DEV100 (SPRECA, AA000Z.CFTYPE), en plus de celles de A / F.
// Méthode B : PV « en dehors » (PV remis s'il est saisi, sinon PV conseillé), majoration « quantité juste » (DEV041F,
// SPCMAJ), frais de stockage 2e formule (E2OPT2, AA000Z CMFS1-3), commission lue dans la table ratio PV / prix de revient
// (AA000Z TRP / TCM) × coefficient du représentant (B000F.ICOEF), PV mini non calculé si prix de cession (AA0007.SOP15).
// Méthode C : marges mini / conseillée et commission par tranches de PRA (F500F, REC200 / REC250).
// =====================================================================
public sealed record EntreesMethodesPied(
    decimal CoefficientRepresentant,    // ICOEF (4,2)
    decimal PvRemisUv,                  // V(37) = F5PVR (DEPVR)
    decimal PvRemisMillePlus,           // VM(37) = F5PVRM (DEPVRM)
    bool QuantiteJuste,                 // E1OPT1 = 'O'
    decimal CoefficientQuantiteJuste,   // WCOMAJ (DEV041F, SPCMAJ)
    bool StockageDeuxiemeFormule,       // E2OPT2 = 'O'
    int EspacementMois,                 // E2MOIS
    string Facturation,                 // E2FATL : '1', '2' ou '3' → CMFS1, CMFS2, CMFS3
    decimal[] CoefficientsStockage,     // CMFS1-3 (4,2)
    bool PrixCession,                   // AA0007.SOP15 = 'O'
    decimal[] RatiosCommission,         // T1 (10 × 3,2) : ratio PV / (prix de revient + taux du PV)
    decimal[] TauxCommission,           // T (10 × 4,4), en % (× 100)
    TranchesMethodeC? Tranches);        // F500F (méthode C)

// F500F : enregistrement 1 (TVL valeurs de PRA 15 × 7,0, TMA marges 15 × 4,4), enregistrement 2 par type de produit et
// catégorie (TYMIN marges mini, TYCON marges conseillées, TYCOM commissions, 15 × 4,4)
public sealed record TranchesMethodeC(decimal[] Valeurs, decimal[] Marges, decimal[] MargesMini, decimal[] MargesConseillees,
    decimal[] Commissions);

// DEV041F : coefficients de majoration « quantité juste » par type de produit, catégorie, sous-catégorie
public sealed record CoefficientsQuantite(string TypeProduit, string Categorie, string SousCategorie, decimal[] Quantites,
    decimal[] Coefficients);

// Résultat propre aux méthodes B et C (zones du récap DEV10015 et commission recalculée)
public sealed record DetailMethodePied(
    decimal TauxCommission,             // F5TCO (DETCO) recalculé
    decimal PvEnDehors,                 // V(38)
    decimal MajorationQuantiteJuste,    // F5CMAJ
    decimal FraisStockageDeuxieme,      // F5MFS de la 2e formule (avant le taux F5TFST)
    decimal PraTotal,                   // V(45) (méthode B) : sous-total PRA + majorations
    decimal PraTotalMillePlus);         // VM(45)

public static class MethodesPied
{
    private static decimal T(decimal v, int d) => CalculDev100.T(v, d);

    // Données des méthodes B et C d'un devis ; null pour les autres méthodes
    public static EntreesMethodesPied? Entrees(Devis devis, ReferentielDevis r)
    {
        var p = r.Parametre;
        var methode = p?.MethodeCoefficient?.Trim() ?? "";
        if (p is null || methode is not ("B" or "C")) return null;
        var coef = r.Entete.Representants.TryGetValue(devis.representant?.Id ?? 0, out var rep) ? rep.Coefficient : 0;
        var type = devis.typeProduit?.Id?.Trim() ?? "";
        var categorie = devis.Categorie?.Id?.Trim() ?? "";
        var sousCategorie = devis.souscategorie?.Id?.Trim() ?? "";
        return new EntreesMethodesPied(coef, devis.PVRemisEnUV, devis.PVRemisMillePlus, devis.quantiteJuste,
            CoefficientQuantiteJuste(r.CoefficientsQuantite, type, categorie, sousCategorie, devis.Quantite),
            (devis.Option2 ?? "").Trim() == "O", devis.EspacementMois, devis.ModeFacturation ?? "", p.CoefficientsStockage,
            p.PrixCession, p.ratiosPV100, p.tauxCommission,
            methode == "C" ? Tranches(r.TranchesMethodeC, r.Societe, type, categorie) : null);
    }

    // SPCMAJ : clés type + catégorie + sous-catégorie, puis type + catégorie, type, cas général ; coefficient de la première
    // quantité ≥ quantité du devis (LOOKUP sur tableau croissant, indicateurs HI / EQ), 0 si aucune
    public static decimal CoefficientQuantiteJuste(IReadOnlyList<CoefficientsQuantite> table, string type, string categorie,
        string sousCategorie, int quantite)
    {
        CoefficientsQuantite? Ligne(string t, string c, string s) =>
            table.FirstOrDefault(x => x.TypeProduit == t && x.Categorie == c && x.SousCategorie == s);
        var l = Ligne(type, categorie, sousCategorie) ?? Ligne(type, categorie, "") ?? Ligne(type, "", "") ?? Ligne("", "", "");
        if (l is null) return 0;
        for (var i = 0; i < l.Quantites.Length; i++)
            if (l.Quantites[i] >= quantite) return l.Coefficients[i];
        return 0;
    }

    // REC250 : rang (1 à 15) de la première valeur ≥ critère parmi les 14 premières (15 si aucune), puis recul tant que
    // la valeur est nulle, puis tant que la valeur associée est nulle
    public static int Rang(decimal critere, decimal[] valeurs, decimal[] associees)
    {
        var x = 1;
        while (x <= 14 && !(critere <= Valeur(valeurs, x))) x++;
        while (x > 1 && Valeur(valeurs, x) == 0) x--;
        while (x > 1 && Valeur(associees, x) == 0) x--;
        return x;
    }

    public static decimal Valeur(decimal[] t, int rang) => rang >= 1 && rang <= t.Length ? t[rang - 1] : 0;

    // Commission de la méthode B : ratio PV / base arrondi au centime, taux de la 10e tranche si ratio ≥ son seuil,
    // sinon de la première tranche dont le seuil ≥ ratio ; 0 si aucune (le RPG garde le taux du calcul précédent)
    public static decimal TauxTableCommission(decimal ratio, decimal[] seuils, decimal[] taux)
    {
        if (seuils.Length < 10 || taux.Length < 10) return 0;
        if (ratio >= seuils[9]) return T(taux[9] / 100, 4);
        for (var i = 0; i < 9; i++)
            if (ratio <= seuils[i]) return T(taux[i] / 100, 4);
        return 0;
    }

    // REC200 : enregistrement 1 (société, '1', '0', catégorie à blanc), enregistrement 2 (société, '2', type de produit,
    // catégorie, sinon catégorie à blanc). donnees : clé (8 car.) et zone de 184 car. de F500F.
    public static TranchesMethodeC? Tranches(IReadOnlyList<(string Cle, string Donnees)> f500f, int societe, string type, string categorie)
    {
        if (f500f.Count == 0) return null;
        var soc = societe.ToString("D4");
        string? Lire(string cle) => f500f.FirstOrDefault(x => x.Cle.PadRight(8)[..8] == cle).Donnees;
        var un = Lire(soc + "10  ");
        var t = (type + " ")[..1];
        var deux = Lire(soc + "2" + t + (categorie + "  ")[..2]) ?? Lire(soc + "2" + t + "  ");
        static decimal[] Zones(string? d, int debut, int nombre, int longueur, int decimales)
        {
            var s = (d ?? "").PadRight(184);
            return [.. Enumerable.Range(0, nombre).Select(i => MargesPostes.Etendu(s.Substring(debut + i * longueur, longueur), decimales) ?? 0)];
        }
        // positions de l'enregistrement moins 9 (la zone commence après la clé)
        return new TranchesMethodeC(Zones(un, 0, 15, 7, 0), Zones(un, 105, 15, 4, 4), Zones(deux, 0, 15, 4, 4),
            Zones(deux, 60, 15, 4, 4), Zones(deux, 120, 15, 4, 4));
    }

    // CMFS1-3 : positions 279 à 290 de la DS AA000Z (CFOPT3 commence en 167)
    public static decimal[] LireCoefficientsStockage(string? cfopt3)
    {
        var t = (cfopt3 ?? "").PadRight(124);
        return [.. Enumerable.Range(0, 3).Select(i => MargesPostes.Etendu(t.Substring(112 + i * 4, 4), 2) ?? 0)];
    }
}

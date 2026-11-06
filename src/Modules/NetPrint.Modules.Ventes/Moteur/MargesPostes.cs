using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Lot S5d : coefficients de marge par poste (F17 de DEV100 : SPKOEF l. 6239, écrans DEV10023 / DEV10024, table D50003)
// et coefficients prix de la version (F14 : écran DEV10025, table D50009, référence DEV042).
//
// Postes (tableaux WPO / WLP / WCO / WCM / WQT / WKF de SPPIED, l. 9370–9460) : « M » Matières (V(5) / VM(5), coef
// CMPMAT d'AA000Z), « P » Papiers (V(4) / VM(4), quantité R(4) ; coef par tranche TVP / TMP : V(4) ≥ TVP(5) → TMP(5),
// sinon la première tranche X avec V(4) ≤ TVP(X)), « S » Ss-traitance (V(6) / VM(6), tranches TVS / TMS), « T » Transport
// (V(29) / VM(29), CMPTRA, alimenté par SPKOEF), puis un poste par atelier + section des opérations (libellé RSLB6,
// coût (taux machine + main d'œuvre) × résultat, mille plus × résultat mille plus, quantité = résultat, coef RSMARG
// de C800F). Coefficient d'un poste : celui du devis (D50003 : DCREF / DCCOF1) s'il existe, sinon la valeur par défaut.
// Par poste : valeur = PR × (1 + coef / 100), tronquée au centime ; PV remis par unité de vente = Σ valeurs (forfait),
// sinon Σ valeurs ÷ quantité (6 déc.) × diviseur ; coefficient moyen = Σ valeurs / (PRA + majorations V(43)).
// Validation : PV remis (F5PVR) et PV remis mille plus (F5PVRM) reportés au récap ; les coefficients de TOUS les
// postes affichés entrent dans D50003 (comme CPO / CKF). En méthodes A et F, le pied n'en dépend pas.
// Branches « prix de cession » (SOP15 = 'O') commentées dans le RPG : ignorées.
// =====================================================================
public sealed record PosteMarge(string Code, string Libelle, decimal Quantite, decimal PrQuantite, decimal PrMillePlus, decimal CoefDefaut);

// Ligne de la fenêtre F17 : coefficient saisissable (5,2)
public sealed class LigneMarge
{
    public string Code { get; init; } = "";
    public string Libelle { get; init; } = "";
    public decimal Quantite { get; init; }
    public decimal PrQuantite { get; init; }
    public decimal PrMillePlus { get; init; }
    public decimal Coef { get; set; }

    public decimal Valeur => MargesPostes.Valeur(PrQuantite, Coef);           // F23VLQ
    public decimal ValeurMillePlus => MargesPostes.Valeur(PrMillePlus, Coef); // F23VLM
}

public sealed record TotauxMarges(decimal Pra, decimal PvRemis, decimal PvRemisMillePlus, decimal PvRemisUv, decimal CoefMoyen);

// Coefficients prix (D50009 / DEV042) : base (1 = prix de revient, 2 = PRA) et 10 coefficients 4,3
public sealed record CoefficientsPrix(string Base, IReadOnlyList<decimal> Coefs)
{
    public const int Nombre = 10;
    public static readonly CoefficientsPrix Vide = new(" ", new decimal[Nombre]);

    public bool Identiques(CoefficientsPrix o) => (Base ?? "").Trim() == (o.Base ?? "").Trim() && Coefs.SequenceEqual(o.Coefs);

    // Aucun contrôle des valeurs dans DEV100 ; la zone 4,3 borne la saisie à 0 – 9,999
    public static string? Controler(string base_, IReadOnlyList<decimal> coefs) =>
        coefs.Any(c => c < 0 || c > 9.999m || decimal.Round(c, 3) != c) ? "Coefficient : de 0 à 9,999 (3 décimales)"
        : (base_ ?? "").Length > 1 ? "Base : un caractère" : null;
}

public static class MargesPostes
{
    private static decimal T(decimal v, int d) => CalculDev100.T(v, d);

    public const string Matieres = "M", Papiers = "P", SousTraitance = "S", Transport = "T";

    // Code de poste (DCREF 4 car.) normalisé pour les comparaisons
    public static string Code(string? code) => (code ?? "").TrimEnd().PadRight(4)[..4];

    public static decimal Valeur(decimal pr, decimal coef) => T(pr * (1 + coef / 100), 2);

    // Coefficient par tranche (TVP / TMP, TVS / TMS)
    public static decimal Tranche(decimal montant, IReadOnlyList<decimal> tranches, IReadOnlyList<decimal> coefs)
    {
        if (tranches.Count < 5 || coefs.Count < 5) return 0;
        if (montant >= tranches[4]) return coefs[4];
        for (var x = 0; x < 5; x++)
            if (montant <= tranches[x]) return coefs[x];
        return 0;
    }

    // Postes fixes M, P, S, T (indices 2 à 5 de WPO) puis les postes atelier + section, dans l'ordre de rencontre
    public static List<PosteMarge> Postes(ParametresGeneraux par, decimal matieres, decimal matieresM, decimal papier,
        decimal papierM, decimal poidsPapier, decimal sousTraitance, decimal sousTraitanceM, decimal port, decimal portM,
        IEnumerable<PosteMarge> operations) =>
    [
        new(Code(Matieres), "Matières", 0, matieres, matieresM, par.CoefMargeMatieres),
        new(Code(Papiers), "Papiers", T(poidsPapier, 2), papier, papierM, Tranche(papier, par.TranchesPapier, par.CoefsPapier)),
        new(Code(SousTraitance), "Ss-traitance", 0, sousTraitance, sousTraitanceM,
            Tranche(sousTraitance, par.TranchesSousTraitance, par.CoefsSousTraitance)),
        new(Code(Transport), "Transport", 0, port, portM, par.CoefMargeTransport),
        .. operations,
    ];

    // Cumul d'une opération dans son poste atelier + section (EVAL de SPPIED : troncature au centime à chaque cumul)
    public static void Cumuler(Dictionary<string, PosteMarge> postes, List<string> ordre, Section? section, decimal tauxHoraire,
        decimal resultat, decimal resultatMp)
    {
        var code = Code((section?.Atelier ?? "").Trim().PadRight(1)[..1] + (section?.Id ?? "").Trim().PadRight(3)[..3]);
        if (!postes.TryGetValue(code, out var p))
        {
            p = new PosteMarge(code, (section?.NomCourt ?? "").Trim(), 0, 0, 0, section?.Marge ?? 0);
            ordre.Add(code);
        }
        postes[code] = p with
        {
            PrQuantite = T(p.PrQuantite + tauxHoraire * resultat, 2),
            PrMillePlus = T(p.PrMillePlus + tauxHoraire * resultatMp, 2),
            Quantite = T(p.Quantite + resultat, 2),
        };
    }

    // Lignes de la fenêtre : coefficient du devis (CPO / CKF) s'il existe, sinon le défaut
    public static List<LigneMarge> Lignes(IEnumerable<PosteMarge> postes, IReadOnlyDictionary<string, decimal> coefsDevis) =>
        [.. postes.Select(p => new LigneMarge
        {
            Code = p.Code, Libelle = p.Libelle, Quantite = p.Quantite, PrQuantite = p.PrQuantite, PrMillePlus = p.PrMillePlus,
            Coef = coefsDevis.TryGetValue(p.Code, out var c) ? c : p.CoefDefaut,
        })];

    // F24PRA, F24PVR, F24PVRM, F24PVU, F24KF
    public static TotauxMarges Totaux(IEnumerable<LigneMarge> lignes, decimal quantite, decimal diviseur, decimal majorations)
    {
        var liste = lignes.ToList();
        var pra = liste.Sum(x => x.PrQuantite);
        var pvr = liste.Sum(x => x.Valeur);
        var pvrm = liste.Sum(x => x.ValeurMillePlus);
        var pvu = diviseur == RecapDevis.Forfait ? pvr : quantite == 0 ? 0 : T(T(pvr / quantite, 6) * diviseur, 2);
        var base100 = pra + majorations;
        var kf = base100 == 0 ? 0 : T(pvr / base100, 4);
        return new TotauxMarges(pra, pvr, pvrm, pvu, kf);
    }

    public static string? Controler(IEnumerable<LigneMarge> lignes) =>
        lignes.Any(x => Math.Abs(x.Coef) > 999.99m || decimal.Round(x.Coef, 2) != x.Coef) ? "Coefficient : -999,99 à 999,99 % (2 décimales)" : null;

    // ---------- Zones étendues d'AA000Z (CFOPT3, positions 167 à 278 de l'enregistrement) ----------
    // Nombre étendu (zoned) : chiffres, signe éventuel dans la dernière position ({ A–I positif, } J–R négatif) ; blanc = 0
    public static decimal? Etendu(string? texte, int decimales)
    {
        var t = (texte ?? "").TrimEnd();
        if (t.Trim() == "") return 0;
        t = t.Replace(' ', '0');
        var dernier = t[^1];
        var negatif = false;
        if (dernier is >= 'J' and <= 'R') { negatif = true; dernier = (char)('1' + (dernier - 'J')); }
        else if (dernier == '}') { negatif = true; dernier = '0'; }
        else if (dernier is >= 'A' and <= 'I') dernier = (char)('1' + (dernier - 'A'));
        else if (dernier == '{') dernier = '0';
        t = t[..^1] + dernier;
        if (!t.All(char.IsAsciiDigit) || !long.TryParse(t, out var n)) return null;
        var v = n / (decimal)Math.Pow(10, decimales);
        return negatif ? -v : v;
    }

    // CFOPT3 : CMPMAT (1–4, 4,2), CMPTRA (5–8), CMPMAJ (9–12), TVP (13–37, 5 × 5,0), TMP (38–62, 5 × 5,2), TVS (63–87), TMS (88–112).
    // false si une zone est mal formée (valeurs laissées à 0)
    public static bool LireParametres(string? cfopt3, ParametresGeneraux p)
    {
        var t = (cfopt3 ?? "").PadRight(112);
        decimal? Z(int debut, int longueur, int dec) => Etendu(t.Substring(debut, longueur), dec);
        var valeurs = new List<decimal?> { Z(0, 4, 2), Z(4, 4, 2) };
        for (var i = 0; i < 5; i++) valeurs.Add(Z(12 + i * 5, 5, 0));
        for (var i = 0; i < 5; i++) valeurs.Add(Z(37 + i * 5, 5, 2));
        for (var i = 0; i < 5; i++) valeurs.Add(Z(62 + i * 5, 5, 0));
        for (var i = 0; i < 5; i++) valeurs.Add(Z(87 + i * 5, 5, 2));
        if (valeurs.Any(v => v is null)) return false;
        p.CoefMargeMatieres = valeurs[0]!.Value;
        p.CoefMargeTransport = valeurs[1]!.Value;
        for (var i = 0; i < 5; i++)
        {
            p.TranchesPapier[i] = valeurs[2 + i]!.Value;
            p.CoefsPapier[i] = valeurs[7 + i]!.Value;
            p.TranchesSousTraitance[i] = valeurs[12 + i]!.Value;
            p.CoefsSousTraitance[i] = valeurs[17 + i]!.Value;
        }
        return true;
    }
}

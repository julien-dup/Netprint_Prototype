using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Précalculs des lignes de fabrication (lot S2a) : port DIRECT du membre RPG PRECALC (DEV100), qui fait foi.
// Les Precalculs de Devis2017 étaient incomplets (NCA, NCC, REG, NFC, NLC, ETU, FOU, POC, FAU, BCO, CBO, NCB absents)
// et plusieurs étaient faux par rapport au RPG (NCP, NPQ, NLA, CAR, F01 à F04) ; les formules d'emballage du port
// WinDev (« 2b + h + 110 »…) reprenaient le commentaire du RPG et non son calcul.
//
// Correspondance des zones RPG :
//   E4CRO / E4CVO / E4CBAS → CouleursRecto / CouleursVerso / CouleursBascule ; E4VIR → VersoIdentique (DDVIR)
//   E4PQDF / E4CLDF → PlaquesDifferentes / CouleursDifferentes ; E4POSE → Poses ; E4PAGE → Pages ; E4NBFT → NbFeuilles
//   E4LRFT / E4HAFT → format de tirage ; E4HAFF / E43CFF → format fini de l'élément ; E1… → en-tête du devis
//   E4CON → support.ConditionnePar ; E4NTR / E4NTRG → ToursUtiles / ToursGacheFixe ; TPPERB → perte de fin de bobine
//   I → rang de l'élément dans DEV100 (1 à 15, 16 = prépresse, 17 = façonnage ; en base 31 et 32)
//   *IN13 → « plat » : type de produit (TTYPDT) 4, 5 ou 6 ; sinon « continu »
// PRECAL est une zone 9,3 : les résultats sont tronqués à 3 décimales comme en RPG (Z-ADD et DIV sans (H)).
// =====================================================================
public static class Precalculs
{
    // Codes connus de PRECALC (SPPRE2)
    public static readonly IReadOnlySet<string> Codes = new HashSet<string>
    {
        "NCP", "NPQ", "NLA", "NPO", "NCA", "NCC", "REG", "NPG", "NP2", "NFC", "NLC", "CAR", "F01", "F02", "F03", "F04",
        "HAT", "SU1", "SU2", "HT0", "HT1", "LT0", "LT1", "PPC", "PGC", "NCR", "NCV", "ETU", "FOU", "POC", "FAU", "BCO",
        "EP1", "EP2", "EP3", "CBO", "NCB",
    };

    // Rang DEV100 de l'élément (31 et 32 en base = 16 et 17 dans DEV100)
    public static int Rang(ElementDevis e) => e.Id switch { 31 => 16, 32 => 17, _ => e.Id };

    // *IN13 = '1' : produit « plat » (TTYPDT 4, 5, 6)
    public static bool EstPlat(Devis? devis) => EstPlat(devis?.Categorie?.produit);
    public static bool EstPlat(string? typeProduit) => typeProduit?.Trim() is "4" or "5" or "6";

    // Calcule le précalcul « code » ; null si le code est inconnu de PRECALC.
    public static decimal? Calculer(string code, ElementDevis e, RubriqueChoisie? rub, decimal perteBobine)
    {
        var d = e.devis;
        var plat = EstPlat(d);
        int i = Rang(e);
        decimal cro = e.CouleursRecto, cvo = e.CouleursVerso, cbas = e.CouleursBascule;
        decimal lrft = e.formatTirage?.Largeur ?? 0, haft = e.formatTirage?.Hauteur ?? 0;
        decimal haff = e.formatFini?.Hauteur ?? 0, c3ff = e.formatFini?.Cote3 ?? 0;
        decimal e1haff = d?.formatFini?.Hauteur ?? 0, e13cff = d?.formatFini?.Cote3 ?? 0, e1lrff = d?.formatFini?.Largeur ?? 0;
        var vir = e.VersoIdentique ?? "";
        decimal res1 = rub?.Reponses[0] ?? 0, res2 = rub?.Reponses[1] ?? 0;

        decimal? r = code switch
        {
            "NCP" => plat ? e.NbFeuilles : 1,
            "NPQ" => PlaquesOuLavages(plat, i, e.PlaquesDifferentes, cro, cvo, cbas, vir),
            "NLA" => PlaquesOuLavages(plat, i, e.CouleursDifferentes, cro, cvo, cbas, vir),
            "NCR" => cro,
            "NCV" => cvo,
            "NPO" => e.Poses,
            "NCA" => d?.NbCahierAssembler ?? 0,
            "NCC" => (d?.NbCahierAssembler ?? 0) + 1,
            "REG" => Reglage(e, i),
            "NPG" => e.Pages,
            "NP2" => e.Pages > 1 ? e.Pages / 2m : 0,
            "NFC" => (d?.NombreCahiers ?? 0) + (d?.NombreCarbones ?? 0),
            "NLC" => d?.LiasseParCarnet ?? 0,
            // CAR : (E1LRFF − 2) × (E1HAFF + 6) × 2 / 1 000 000, arrondi (MULT(H))
            "CAR" => Math.Round(Tronque(Tronque(e1lrff - 2, 2) * Tronque(e1haff + 6, 2) * 2, 4) * 0.000001m, 3, MidpointRounding.AwayFromZero),
            "F01" => plat ? e.Poses * e.Pages : (cvo > 0 && vir != "O" ? 2 : 1) * e.Poses,
            "F02" => plat ? e.Poses * e.Pages / 2m : (cvo > 0 && vir != "O" ? 2 : 1) * e.Poses / 2m,
            "F03" => plat ? Tronque(e.Pages / 2m, 3) * (cro + cvo) : cro + cvo,
            "F04" => plat ? F04Plat(e, cro, cvo, cbas) : (cro + cvo) * e.Poses,
            "HAT" => haft + 150,
            "HT0" => haft,
            "HT1" => haft + 10,
            "LT0" => lrft,
            "LT1" => lrft + 10,
            "PPC" => lrft < haft ? lrft : haft,
            "PGC" => lrft > haft ? lrft : haft,
            "SU1" => res1 * res2 / 100,
            "SU2" => res1 * res2 / 1000,
            // Emballages : format fini de l'élément s'il est renseigné, sinon celui du devis
            "ETU" => haff > 0 ? 2 * haff + c3ff + 80 : 2 * e1haff + e13cff + 80,
            "FOU" => c3ff > 0 ? c3ff + 50 : e13cff + 50,
            "POC" => haff > 0 ? 2 * c3ff + haff + 50 : 2 * e13cff + e1haff + 50,
            "FAU" => haff > 0 ? 2 * haff + c3ff + 65 : 2 * e1haff + e13cff + 65,
            "BCO" => haff > 0 ? 2 * haff + 2 * c3ff + 65 : 2 * e1haff + 2 * e13cff + 65,
            "EP1" => Epaisseur(e, 1),
            "EP2" => Epaisseur(e, 2),
            "EP3" => Epaisseur(e, 3),
            "CBO" => e.support?.ConditionnePar ?? 0,
            "NCB" => ChangementsBobine(e, perteBobine, haft),
            _ => null,
        };
        return r is null ? null : Tronque(r.Value, 3);
    }

    // NPQ / NLA : en continu, la saisie « plaques (couleurs) différentes » remplace le calcul pour l'élément 1 si elle
    // est renseignée, et pour les éléments suivants dans tous les cas (test RPG « I=1 et DF≠0, ou I>1 ») ;
    // sinon recto + verso − basculé, ou max(recto, verso) en plat si le verso est identique au recto (VIR ≠ 'N').
    private static decimal PlaquesOuLavages(bool plat, int i, int differentes, decimal cro, decimal cvo, decimal cbas, string vir)
    {
        if (!plat)
            return (i == 1 && differentes != 0) || i > 1 ? differentes : cro + cvo - cbas;
        return vir == "N" ? cro + cvo - cbas : Math.Max(cro, cvo);
    }

    // REG : le réglage n'est compté qu'une fois par machine (0 si un élément précédent utilise la même machine).
    // Prépresse et façonnage : le RPG laisse PRECAL inchangé ; on renvoie 0.
    private static decimal Reglage(ElementDevis e, int i)
    {
        if (i is 16 or 17 || e.devis is null) return 0;
        var section = e.machineImpression?.Id ?? "";
        return e.devis.Elements.Any(x => Rang(x) < i && (x.machineImpression?.Id ?? "") == section) ? 0 : 1;
    }

    private static decimal F04Plat(ElementDevis e, decimal cro, decimal cvo, decimal cbas)
    {
        var p = Tronque(e.Pages / 2m, 3) * e.Poses * (cro + cvo);
        return cbas > 0 ? p / 2 : p;
    }

    // EP1 / EP2 / EP3 : épaisseur en mm, 1/10 mm, microns (unité inconnue : 0, le RPG ne renseigne pas PRECAL)
    private static decimal Epaisseur(ElementDevis e, int cible)
    {
        var ep = e.support?.epaisseur;
        if (ep is null) return 0;
        var unite = (ep.Unite ?? "").Trim();
        decimal facteur = (unite, cible) switch
        {
            ("MM", 1) => 1, ("MM", 2) => 10, ("MM", 3) => 1000,
            ("/10", 1) => 0.1m, ("/10", 2) => 1, ("/10", 3) => 100,
            (_, 1) when EstMicron(unite) => 0.001m, (_, 2) when EstMicron(unite) => 0.01m, (_, 3) when EstMicron(unite) => 1,
            _ => 0,
        };
        return ep.Longueur * facteur;
    }

    private static bool EstMicron(string unite) => unite is "µ" or "U" or "u";

    // NCB : nombre de changements de bobine = bobines nécessaires − 1
    private static decimal ChangementsBobine(ElementDevis e, decimal perteBobine, decimal haft)
    {
        decimal con = e.support?.ConditionnePar ?? 0;
        if (con <= perteBobine || haft <= 0) return 0;
        var utile = Tronque(con - perteBobine, 2);
        var toursParBobine = Math.Truncate(utile / (haft / 1000));   // wtrdansbob : zone 7,0
        if (toursParBobine <= 0) return 0;
        // PRECALC : E4NTR (tours avec la gâche variable, CALNTR) + E4NTRG ; reste de la division dans une zone 3,0 (mvr) :
        // seuls ses 3 derniers chiffres comptent, comme dans le RPG
        decimal tours = CalculDev100.Calntr(e).Ntr + e.ToursGacheFixe;
        var bobines = Math.Truncate(tours / toursParBobine);
        if ((tours - bobines * toursParBobine) % 1000 > 0) bobines += 1;
        return bobines - 1;
    }

    internal static decimal Tronque(decimal v, int decimales)
    {
        var f = decimales switch { 2 => 100m, 3 => 1000m, 4 => 10000m, _ => 1m };
        return Math.Truncate(v * f) / f;
    }
}

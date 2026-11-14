namespace NetPrint.Noyau.Papier;

// =====================================================================
// Conversion d'une quantité de papier d'une unité vers une autre (port de STO141B, « conversions batch multiples »).
// Unités : UN feuilles, ML mètres linéaires, KG kilos, M2 mètres carrés, CM cent mètres carrés, CK cent kilos, RA rames
// (500 feuilles), LM le mille, TO tonnes. Feuille (F) ou bobine (B) : si non précisé, bobine quand la hauteur est nulle.
// Repris pour l'instant : conversions depuis les feuilles (UN) et les mètres linéaires (ML), utilisées par l'ouverture des
// dossiers de fabrication (DOS500 : quantité de papier d'un élément en unité de stock). Le moteur du devis a ses propres
// conversions depuis le kilo (CalculDev100.ConvertirDepuisKg). null : conversion non prévue par STO141B (code retour 1).
// Précision des zones du RPG : HAUTMM / LARGMM 15,4 tronquées, SURFM2 / POIDGR / POIDKG 20,8, SURFTT / résultat 20,9 ;
// MULT(H) / DIV(H) arrondissent, MULT / DIV tronquent.
// =====================================================================
public static class ConversionsPapier
{
    // Couples admis (table TOPT de STO141B) : origine + destination + F/B
    private static readonly HashSet<string> Prevues =
    [
        "UNKGF", "UNKGB", "UNM2F", "UNM2B", "UNUNF", "UNCMF", "UNCMB", "UNCKF", "UNCKB", "UNRAF", "UNLMB", "UNLMF", "UNTOF", "UNTOB",
        "MLKGB", "MLM2B", "MLMLB", "MLCMB", "MLCKB", "MLTOF", "MLTOB",
    ];

    public static decimal? Convertir(decimal quantite, string de, string vers, string feuilleOuBobine, int largeur, int hauteur, int grammage)
    {
        de = (de ?? "").Trim().ToUpperInvariant();
        vers = (vers ?? "").Trim().ToUpperInvariant();
        var q = T(quantite, 3);   // ZN8D3
        if (de == vers) return q;
        var fb = (feuilleOuBobine ?? "").Trim().ToUpperInvariant();
        if (fb == "") fb = hauteur == 0 ? "B" : "F";
        if (!Prevues.Contains(de + vers + fb)) return null;

        var hautM = T(hauteur / 1000m, 4);
        var largM = T(largeur / 1000m, 4);
        decimal r;
        switch (de + vers)
        {
            // Depuis des feuilles : surface d'une feuille, puis poids ou surface totale
            case "UNKG":
            {
                var surf = H(hautM * largM, 8);
                var poidsGr = T(surf * grammage, 8);
                var poidsKg = H(poidsGr / 1000m, 8);
                r = H(poidsKg * q, 9);
                break;
            }
            case "UNM2":
                r = H(H(hautM * largM, 8) * q, 9);
                break;
            case "UNCM":
            {
                var surfTotale = H(H(hautM * largM, 8) * q, 8);
                r = H(surfTotale / 100m, 9);
                break;
            }
            case "UNCK":
            case "UNTO":
            {
                var surf = H(hautM * largM, 8);
                var poidsGr = T(T(surf * grammage, 8) * q, 8);
                r = H(poidsGr / (de + vers == "UNCK" ? 100_000m : 1_000_000m), 9);
                break;
            }
            case "UNRA":
                r = H(q / 500m, 9);
                break;
            case "UNLM":
                r = T(q / 1000m, 9);
                break;
            // Depuis des mètres linéaires (bobine) : surface = mètres × laize
            case "MLKG":
            case "MLCK":
            case "MLTO":
            {
                var surf = H(q * largM, 8);
                var poidsGr = T(surf * grammage, 8);
                var poidsKg = H(poidsGr / 1000m, de + vers == "MLKG" ? 9 : 8);
                r = (de + vers) switch
                {
                    "MLKG" => poidsKg,
                    "MLCK" => H(poidsKg / 100m, 9),
                    _ => H(poidsKg / 1000m, 9),
                };
                break;
            }
            case "MLM2":
                r = H(q * largM, 9);
                break;
            case "MLCM":
                r = H(H(q * largM, 9) / 100m, 9);
                break;
            default:
                return null;
        }
        return r;
    }

    private static readonly decimal[] Puissances = [1m, 10m, 100m, 1_000m, 10_000m, 100_000m, 1_000_000m, 10_000_000m, 100_000_000m, 1_000_000_000m];
    private static decimal T(decimal v, int d) => Math.Truncate(v * Puissances[d]) / Puissances[d];
    private static decimal H(decimal v, int d) => Math.Round(v, d, MidpointRounding.AwayFromZero);
}

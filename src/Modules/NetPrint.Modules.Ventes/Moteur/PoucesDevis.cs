namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Hauteurs en pouces (lot S3c-8), d'après DEV100 (POUCE2) et DEVIMPO (poucetomm, mmtopouce).
// Un devis « en pouces » (E1CODH = 'P') garde ses hauteurs en pouces et sixièmes de pouce, stockées comme DEV100 dans
// les zones numériques sans virgule : 114 = 11 pouces 4/6 (MOVEL d'une zone à 4 chiffres entiers dans HAU 4,1 → 11,4).
// Les largeurs restent en millimètres. Une machine a sa propre unité de hauteur (AA000J.MTPOUM).
//   - Hau (MOVEL zone → HAU 4,1) et Stocke (MOVE HAU → zone 4,0) : notation stockée 114 ↔ notation 11,4 ;
//   - Pouce2 (POUCE2) : pouces,sixièmes → mm arrondi au dixième (HAUM2 5,1) ;
//   - PouceVersMm (poucetomm) : pouces,sixièmes → mm arrondi à l'unité (4,0) ;
//   - MmVersPouce (mmtopouce) : mm → pouces,sixièmes (sixième arrondi au-dessus seulement si la fraction dépasse 0,9).
// Code hauteur blanc = millimètres (DEV100 reprend VDCODH à l'ouverture d'un devis sans code).
// =====================================================================
public static class PoucesDevis
{
    private static decimal T(decimal v, int d) => CalculDev100.T(v, d);
    private static decimal H(decimal v, int d) => CalculDev100.H(v, d);

    public static bool EstPouces(string? codeHauteur) => (codeHauteur ?? "").Trim().ToUpperInvariant() == "P";
    public static string Code(string? codeHauteur) => EstPouces(codeHauteur) ? "P" : "M";

    // MOVEL d'une zone à 4 chiffres entiers (4,0, 5,1, 6,2) dans HAU (4,1) : 114 → 11,4
    public static decimal Hau(decimal zone) => T(T(zone, 0) % 10000 / 10, 1);

    // MOVE de HAU (4,1) dans une zone 4,0 : 11,4 → 114
    public static decimal Stocke(decimal hau) => T(T(hau, 1) * 10, 0) % 10000;

    private static (decimal Pouces, decimal Sixiemes) Decomposer(decimal hau)
    {
        var p = T(hau, 0);
        return (p % 1000, T(hau - p, 1));                                       // HAUP 3,0 ; HAU6P 1,1
    }

    public static decimal Pouce2(decimal hau)
    {
        var (p, s) = Decomposer(hau);
        return H(T(25.4m * p, 4) + T(42.333m * s, 6), 1) % 10000;             // ADD(H) dans HAUM2 5,1
    }

    // Hauteur stockée → mm entiers (HAUM 4,0 de TABMAC) : poucetomm pour un devis en pouces, sinon troncature
    public static decimal HauteurMm(decimal zone, string? codeHauteur) =>
        EstPouces(codeHauteur) ? PouceVersMm(Hau(zone)) : T(zone, 0) % 10000;

    public static decimal PouceVersMm(decimal hau)
    {
        var (p, s) = Decomposer(hau);
        return H(T(25.4m * p, 4) + T(42.333m * s, 6), 0) % 10000;             // ADD(H) dans WMMM 4,0
    }

    public static decimal MmVersPouce(decimal mm)
    {
        var dimmm = T(mm, 1) % 1000;                                            // paramètre 4,1
        var z154 = T(dimmm / 4.23333m, 4);
        var z150 = T(z154, 0);
        if (z154 - z150 > 0.9m) z150 += 1;                                      // arrondi au sixième supérieur
        var haup = T(z150 / 6, 0);
        var sixiemes = (z150 - haup * 6) % 10;                                  // MVR dans HAU6P2 1,0
        return (haup % 1000 + sixiemes / 10) % 1000;
    }

    // Hauteur (zone stockée) convertie vers l'unité cible (SPMACH) : 'P' = mm → pouces, sinon pouces → mm
    public static decimal Convertir(decimal zone, string cible) =>
        cible == "P" ? Stocke(MmVersPouce(T(zone, 0))) : PouceVersMm(Hau(zone));
}

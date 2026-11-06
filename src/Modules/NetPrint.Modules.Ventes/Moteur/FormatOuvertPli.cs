namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Format ouvert calculé par le type de pli : sous-programme SPFMOU de DEV100 (l. 17184–17218), lot S3c-9.
// Appelé quand le format ouvert n'est pas saisi pour un produit plat (*IN13) : SPCTR4 (contrôle de cohérence, 14316),
// SPIMPF (imposition feuille, 16687) et CALNTR (poids format ouvert, 11955).
//   - orientation (KORIEN) : 'F' (française), 'I' (italienne) si la hauteur finie est inférieure à la largeur ;
//   - AA0001 lu par société + type de pli + nombre de pages + orientation ; absent : format ouvert nul (erreur 11 de
//     SPFMOU, écrasée par l'erreur 10 « format ouvert nul » chez l'appelant) ;
//   - largeur = largeur finie × PINF1C, hauteur = hauteur finie × PINF2C (coefficient nul : dimension nulle) ;
//   - double coupe : si une taille de fond perdu est saisie (même sans fond perdu), W4TFON = 2 × taille,
//     largeur + PINDC1 × W4TFON, hauteur + PINDC2 × W4TFON ;
//   - dépassant / grecquage (D ou G) de taille non nulle : largeur + PINFDE × taille.
// Zones : W4LRFO / W4HAFO comme E4LRFO (6,2) ; W4TFON 4,1 ; Z40 5,1 (défini ainsi dans AA0001R et ARC100, pas dans
// DEV100) ; MULT sans (H) : troncature ; ADD(H) d'une zone à 1 décimale dans une zone à 2 décimales : exact.
// Le format ouvert calculé n'est pas reporté dans l'élément (E9LRFO / E9HAFO restent à 0, comme DEV100).
// =====================================================================

// Ligne d'AA0001 : paramètres d'imposition d'un type de pli
public sealed record PliImposition(string Pli, int Pages, string Orientation, string Libelle,
    int FoisPremierCote,      // PINF1C : nombre de fois la largeur finie
    int FoisDoubleCoupe1,     // PINDC1 : double coupe en largeur
    int FoisSecondCote,       // PINF2C : nombre de fois la hauteur finie
    int FoisDoubleCoupe2,     // PINDC2 : double coupe en hauteur
    int FoisDepassant);       // PINFDE : dépassant / grecquage

public sealed record FormatOuvertCalcule(decimal Largeur, decimal Hauteur, bool PliTrouve);

public static class FormatOuvertPli
{
    private static decimal T(decimal v, int d) => CalculDev100.T(v, d);

    public static string Orientation(decimal largeurFinie, decimal hauteurFinie) => hauteurFinie < largeurFinie ? "I" : "F";

    // largeurFinie / hauteurFinie : W4LRFF / W4HAFF (hauteur en mm pour un devis en pouces) ;
    // plis : recherche dans AA0001 (type de pli, pages, orientation)
    public static FormatOuvertCalcule Calculer(decimal largeurFinie, decimal hauteurFinie, string? pli, int pages,
        decimal tailleFondPerdu, string? depassant, decimal tailleDepassant, Func<string, int, string, PliImposition?>? plis)
    {
        var p = plis?.Invoke((pli ?? "").Trim(), pages, Orientation(largeurFinie, hauteurFinie));
        if (p is null) return new(0, 0, false);
        decimal lrfo = 0, hafo = 0;
        if (p.FoisPremierCote != 0) lrfo = T(largeurFinie * p.FoisPremierCote, 2);
        if (p.FoisSecondCote != 0) hafo = T(hauteurFinie * p.FoisSecondCote, 2);
        // Double coupe
        if (tailleFondPerdu != 0)
        {
            var w4tfon = T(tailleFondPerdu * 2, 1);
            lrfo = T(lrfo + T(p.FoisDoubleCoupe1 * w4tfon, 1), 2);
            hafo = T(hafo + T(p.FoisDoubleCoupe2 * w4tfon, 1), 2);
        }
        // Dépassant / grecquage
        if ((depassant ?? "").Trim() != "" && tailleDepassant != 0)
            lrfo = T(lrfo + T(p.FoisDepassant * tailleDepassant, 1), 2);
        return new(lrfo, hafo, true);
    }
}

using NetPrint.Noyau.Papier;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Recalcul des quantités de papier d'un élément pour la quantité du dossier (DOS500 SPRECE), à toute création dont la quantité
// n'est pas celle du devis (dossier précédent, copie, renouvellement, fiche produit, OF d'après un devis avec une autre quantité).
// ÉCART (David, 14/11) : comme le devis (DEV100, CalculDev100.Calntr, règle recopiée : Production n'appelle pas le moteur des
// Ventes), les tours de l'hypothèse sont arrondis au-dessus et les tours au mille valent au moins 1 ; DOS500 tronquait, et pouvait
// planifier moins que la quantité (20 000 ex. sur 48 poses : 416 tours = 19 968 ex.). Mesuré sur 3 000 éléments d'OF de NP11F :
// tours identiques dans 93,8 % des cas (53 % en tronquant) ; les autres écarts ont une autre origine (saisie ou recalcul
// ultérieur). Comme le devis, les tours nets (quantité / exemplaires par tour) restent tronqués. Précision des zones du RPG :
// nombres de tours F3NTR / F3NTRH / F3NTRM / gâche 8,0, mètres F3NML 7,0, Z154 15,4, Z156 15,6, quantités F3QTNF / F3QTE 10,3 ;
// DIV et MULT tronquent, sauf l'arrondi ci-dessus.
//   - exemplaires par tour : CCNEXP (1 si nul, ou si le pliage CCEXPL n'est pas « E ») ;
//   - tours nets = (quantité de l'élément F3QTEE, sinon du dossier) / exemplaires ; tours au mille = 1000 / exemplaires ;
//   - tours de l'hypothèse = tours nets × idem / poses, quotient à 4 décimales arrondi au tour supérieur ; gâche proportionnelle = tours × gâche de l'élément (sinon du dossier) / 100 ;
//   - mètres linéaires = hauteur de tirage (mm ; pouces convertis si le dossier est en pouces) / 1000 × (tours + gâche fixe) ;
//   - tours au mille × idem / poses (au moins 1), majorés de la gâche si le type de produit est « mille plus » (AA0002.TPMILL = O) ;
//   - quantité en unité de stock : mètres (bobine) ou feuilles (tours + gâche fixe, par feuille au format de tirage), convertis
//     comme STO141B si l'unité diffère ; conversion impossible : quantité inchangée ; unité de stock vide : 0.
// =====================================================================
internal static class RecalculElements
{
    internal sealed record Dossier(decimal Quantite, decimal ExemplairesParTour, string Pliage, string CodeHauteur, decimal Gache, bool MillePlus);

    internal sealed record Element(decimal QuantiteElement, decimal Idem, decimal Poses, decimal Gache, decimal GacheFixe, decimal FeuillesFormat,
        decimal HauteurTirage, string UniteStock, string FeuilleOuBobine, int LargeurPapier, int HauteurPapier, int Grammage, decimal QuantiteActuelle);

    internal sealed record Resultat(decimal Tours, decimal ToursMille, decimal Metres, decimal QuantiteMetres, decimal QuantiteFeuilles,
        decimal Quantite);

    private static decimal T(decimal v, int d)
    {
        var f = d switch { 0 => 1m, 3 => 1000m, 4 => 10000m, _ => 1000000m };
        return Math.Truncate(v * f) / f;
    }

    public static Resultat Recalculer(Element e, Dossier d, decimal quantiteFeuillesActuelle)
    {
        var exemplaires = d.ExemplairesParTour == 0 || d.Pliage != "E" ? 1m : d.ExemplairesParTour;
        var tours = T((e.QuantiteElement != 0 ? e.QuantiteElement : d.Quantite) / exemplaires, 0) % 100_000_000;
        var toursMille = T(1000m / exemplaires, 0);
        var metres = (d.CodeHauteur == "P" ? HauteurPoucesEnMm(e.HauteurTirage) : e.HauteurTirage) % 10_000_000;

        var z154 = T(e.Idem * tours, 4);
        // Tours de l'hypothèse : quotient tronqué à 4 décimales (Z154 15,4), arrondi au tour supérieur, comme le devis
        var toursHypothese = e.Poses > 0 ? Math.Ceiling(T(z154 / e.Poses, 4)) : T(z154, 0);
        var gache = e.Gache != 0 ? e.Gache : d.Gache;
        var gacheProportionnelle = T(T(toursHypothese * gache, 0) / 100, 0);
        tours = (toursHypothese + gacheProportionnelle) % 100_000_000;

        var toursTotal = (tours + e.GacheFixe) % 100_000_000;
        metres = T(T(metres / 1000, 6) * toursTotal, 0) % 10_000_000;

        z154 = d.MillePlus ? T(gache / 100, 4) + 1 : 1;
        z154 = T(T(z154 * e.Idem, 4) * toursMille, 4);
        if (e.Poses > 0) toursMille = Math.Max(1, T(z154 / e.Poses, 0) % 100_000_000);   // au moins 1, comme le devis

        var quantiteMetres = metres;
        var quantiteFeuilles = quantiteFeuillesActuelle;
        var unite = e.UniteStock.Trim();
        decimal quantite;
        if (unite == "") quantite = 0;
        else if (e.FeuilleOuBobine == "B")
            quantite = unite == "ML" ? metres : Convertir(metres, "ML") ?? e.QuantiteActuelle;
        else
        {
            quantiteFeuilles = tours + e.GacheFixe;
            if (e.FeuillesFormat > 1) quantiteFeuilles = T(quantiteFeuilles / e.FeuillesFormat, 3);
            quantite = unite == "UN" ? quantiteFeuilles : Convertir(quantiteFeuilles, "UN") ?? e.QuantiteActuelle;
        }
        return new Resultat(tours, toursMille, metres, quantiteMetres, quantiteFeuilles, quantite);

        decimal? Convertir(decimal q, string de) =>
            ConversionsPapier.Convertir(q, de, unite, e.FeuilleOuBobine, e.LargeurPapier, e.HauteurPapier, e.Grammage) is { } r ? T(r, 3) : null;
    }

    // Hauteur en pouces et sixièmes stockée sans virgule (114 = 11 pouces 4/6) → mm arrondis à l'unité (MOVE dans HAU 4,1 puis
    // poucetomm de DEVIMPO, comme PoucesDevis.PouceVersMm des devis)
    internal static decimal HauteurPoucesEnMm(decimal zone)
    {
        var hau = Math.Truncate(zone) % 10000 / 10;
        var pouces = Math.Truncate(hau) % 1000;
        var sixiemes = hau - Math.Truncate(hau);
        return Math.Round(T(25.4m * pouces, 4) + T(42.333m * sixiemes, 6), 0, MidpointRounding.AwayFromZero) % 10000;
    }
}

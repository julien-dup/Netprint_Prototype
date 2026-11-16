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
// Poids détaillé de l'élément (DOS520 SPPOID, écran DOS52009, lot P3c), affiché seulement :
//   - poids d'une feuille = laize × hauteur du papier (hauteur de tirage si elle est nulle ; convertie si le dossier est en
//     pouces) / 10⁶, divisé par les feuilles au format de tirage s'il y en a plus d'une, × grammage / 1000 × (1 + macule du type
//     de produit AA0002.TPMACU / 100), en kg : comme CALNTR de DOS520 (W3HAFP, E3PDFP), même pour une bobine ;
//   - tours utiles (de l'hypothèse), de gâche fixe et de gâche proportionnelle ; poids = tours × poids d'une feuille ;
//   - mètres = hauteur de tirage / 1000 × tours (arrondis pour les gâches, MULT(H)) ; m² = mètres × laize / 1000 ;
//   - total avec la tolérance de livraison du dossier (CCTOLP) : (utiles + gâche proportionnelle) × (100 + tolérance) / 100
//     + gâche fixe ; sans tolérance, pas de total toléré.
// =====================================================================
public static class RecalculElements
{
    public sealed record Dossier(decimal Quantite, decimal ExemplairesParTour, string Pliage, string CodeHauteur, decimal Gache, bool MillePlus,
        decimal Tolerance = 0, decimal Macule = 0);

    public sealed record Element(decimal QuantiteElement, decimal Idem, decimal Poses, decimal Gache, decimal GacheFixe, decimal FeuillesFormat,
        decimal HauteurTirage, string UniteStock, string FeuilleOuBobine, int LargeurPapier, int HauteurPapier, int Grammage, decimal QuantiteActuelle);

    public sealed record Resultat(decimal Tours, decimal ToursMille, decimal Metres, decimal QuantiteMetres, decimal QuantiteFeuilles,
        decimal Quantite);

    // Une ligne de DOS52009 : tours, poids (kg), mètres linéaires et m²
    public sealed record LignePoids(decimal Tours, decimal Poids, decimal Metres, decimal MetresCarres);

    public sealed record DetailPoids(decimal PoidsFeuille, LignePoids Utile, LignePoids GacheFixe, LignePoids GacheVariable, LignePoids Total,
        decimal Tolerance, LignePoids? TotalTolere);

    public static DetailPoids Poids(Element e, Dossier d)
    {
        var (_, utiles, gacheVariable) = ToursHypothese(e, d);
        decimal Mm(decimal hauteur) => d.CodeHauteur == "P" ? HauteurPoucesEnMm(hauteur) : hauteur;

        var majoration = d.Macule / 100 + 1;
        var surface = T(e.LargeurPapier * Mm(e.HauteurPapier != 0 ? e.HauteurPapier : e.HauteurTirage) / 1_000_000m, 9);
        if (e.FeuillesFormat > 1) surface = T(surface / e.FeuillesFormat, 9);
        var poidsFeuille = T(T(surface * e.Grammage / 1000, 9) * majoration, 9);

        var hauteurTirage = T(Mm(e.HauteurTirage) / 1000, 4);
        LignePoids Ligne(decimal t, decimal metres) => new(t, t * poidsFeuille, metres, metres * e.LargeurPapier / 1000);
        var utile = Ligne(utiles, T(T(Mm(e.HauteurTirage) / 1000, 6) * utiles, 0));
        var fixe = Ligne(e.GacheFixe, Math.Round(hauteurTirage * e.GacheFixe, 0, MidpointRounding.AwayFromZero));
        var variable = Ligne(gacheVariable, Math.Round(hauteurTirage * gacheVariable, 0, MidpointRounding.AwayFromZero));
        var total = new LignePoids(utile.Tours + fixe.Tours + variable.Tours, utile.Poids + fixe.Poids + variable.Poids,
            utile.Metres + fixe.Metres + variable.Metres, utile.MetresCarres + fixe.MetresCarres + variable.MetresCarres);
        decimal Tolere(decimal u, decimal v, decimal f) => (u + v) * (100 + d.Tolerance) / 100 + f;
        var tolere = d.Tolerance == 0 ? null : new LignePoids(Tolere(utile.Tours, variable.Tours, fixe.Tours), Tolere(utile.Poids, variable.Poids, fixe.Poids),
            Tolere(utile.Metres, variable.Metres, fixe.Metres), Tolere(utile.MetresCarres, variable.MetresCarres, fixe.MetresCarres));
        return new DetailPoids(poidsFeuille, utile, fixe, variable, total, d.Tolerance, tolere);
    }

    private static decimal T(decimal v, int d)
    {
        var f = d switch { 0 => 1m, 3 => 1000m, 4 => 10000m, 6 => 1000000m, _ => 1000000000m };
        return Math.Truncate(v * f) / f;
    }

    // Exemplaires par tour, tours de l'hypothèse (quotient tronqué à 4 décimales, Z154 15,4, arrondi au tour supérieur comme le
    // devis) et gâche proportionnelle
    private static (decimal Exemplaires, decimal Hypothese, decimal GacheProportionnelle) ToursHypothese(Element e, Dossier d)
    {
        var exemplaires = d.ExemplairesParTour == 0 || d.Pliage != "E" ? 1m : d.ExemplairesParTour;
        var tours = T((e.QuantiteElement != 0 ? e.QuantiteElement : d.Quantite) / exemplaires, 0) % 100_000_000;
        var z154 = T(e.Idem * tours, 4);
        var hypothese = e.Poses > 0 ? Math.Ceiling(T(z154 / e.Poses, 4)) : T(z154, 0);
        return (exemplaires, hypothese, T(T(hypothese * (e.Gache != 0 ? e.Gache : d.Gache), 0) / 100, 0));
    }

    public static Resultat Recalculer(Element e, Dossier d, decimal quantiteFeuillesActuelle)
    {
        var (exemplaires, toursHypothese, gacheProportionnelle) = ToursHypothese(e, d);
        var toursMille = T(1000m / exemplaires, 0);
        var metres = (d.CodeHauteur == "P" ? HauteurPoucesEnMm(e.HauteurTirage) : e.HauteurTirage) % 10_000_000;
        var gache = e.Gache != 0 ? e.Gache : d.Gache;
        decimal z154;
        var tours = (toursHypothese + gacheProportionnelle) % 100_000_000;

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

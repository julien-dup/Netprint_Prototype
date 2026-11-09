using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Lot S5h : tableaux de calcul des lignes (TABMAC, source NP11/TABMAC.rpgle incluse dans DEV100 ; SPLETC, SPRCHR).
// - Tableaux de la référence de la ligne (section + opération, fournisseur + opération…), tous, dans l'ordre TMSEQ.
// - Aucun et ligne « opération » (CCOMS = 'O') : enchaînement des tableaux de la section CAD (cadence), RED, R01 à R05
//   (réductions en %, résultat dans le nombre), SEU (seuil en %), LIM (limite) : la plus petite cadence ; DIV, QTE ;
//   puis le premier tableau générique « *** + opération », sinon « section + *** ».
// - SPLETC : abscisse (sauf tableau spécial) et ordonnée recherchées selon TMRCHX / TMRCHY ; tableau spécial : une ligne
//   d'ordonnée porte cadence, quantité, temps, nombre, diviseur (TMCAD… = 'O'). Recherche en erreur : résultat 1, écrit
//   seulement si la zone vaut 0. Résultats F / P : prix (matière, sous-traitance).
// - Hypothèse automatique sans recalcul des cadences (cRecCad = 'N') : tableaux de cadence ignorés, cadence d'origine.
// Ligne forcée (TNMDIF = '*') : tableau relu seulement si un critère a changé depuis l'ouverture (MoteurDevis, revue du 09/11).
// =====================================================================
public sealed class ValeursTableau
{
    public decimal Cadence { get; set; }            // TNCAD 6,0
    public decimal Quantite { get; set; }           // TNQT 11,3
    public decimal Temps { get; set; }              // TNTPU 4,2
    public decimal Nombre { get; set; }             // TNNBR 3,0
    public decimal Diviseur { get; set; }           // TNDIV 8,0
    public decimal PrixFixe { get; set; }           // TNPXFP 7,2
    public decimal PrixProportionnel { get; set; }  // TNPXF 7,2
    public bool PrixTableau { get; set; }           // *IN40 : prix donné par un tableau (CALM ne relit pas la matière)
}

internal static class TableauxMachine
{
    public static readonly string[] Reductions = ["RED", "R01", "R02", "R03", "R04", "R05"];

    // Zone RPG : décimales tronquées, chiffres de gauche perdus au-delà de la taille
    public static decimal Zone(decimal v, int entiers, int decimales)
    {
        var t = CalculDev100.T(v, decimales);
        var max = 1m;
        for (var i = 0; i < entiers; i++) max *= 10;
        return t % max;
    }

    // Rang (1 à 10) de l'abscisse, 0 si non trouvée. '=' : égale ; '>' : première ≥ (LOOKUP HI / EQ sur tableau
    // croissant) ; '<' : première strictement supérieure à la valeur
    public static int RangAbscisse(TableauCalcul t, decimal valeur)
    {
        var mode = (t.modeRechercheX ?? "").Trim();
        for (var i = 0; i < 10; i++)
        {
            var a = t.abcisses[i];
            if (mode == "=" && valeur == a || mode == ">" && a >= valeur || mode == "<" && valeur < a) return i + 1;
        }
        return 0;
    }

    // Rang (1 à 20) de l'ordonnée, 0 si non trouvée. '=' et '>' comme l'abscisse ; '<' : DERNIÈRE ordonnée strictement
    // inférieure à la valeur (boucle sans sortie), les suivantes nulles ignorées (ORD2(X) COMP 0 si déjà trouvée)
    public static int RangOrdonnee(TableauCalcul t, decimal valeur)
    {
        var mode = (t.modeRechercheY ?? "").Trim();
        var rang = 0;
        for (var i = 0; i < 20; i++)
        {
            var o = t.ordonnees[i];
            if (mode == "=" && valeur == o || mode == ">" && o >= valeur) return i + 1;
            if (mode == "<" && o < valeur && !(rang > 0 && o == 0)) rang = i + 1;
        }
        return rang;
    }

    // SPLETC : lecture d'un tableau et écriture du ou des résultats dans les valeurs de la ligne
    public static void Lire(TableauCalcul t, decimal abscisse, decimal ordonnee, ValeursTableau v, bool cadencesFigees)
    {
        var type = (t.TypeResultat ?? "").Trim();
        if (cadencesFigees && (t.Special ? t.ResultatCadence : type == "C")) return;
        if (t.Special)
        {
            var i2 = RangOrdonnee(t, ordonnee);
            var erreur = i2 == 0;
            var debut = (Math.Max(i2, 1) - 1) * 10;
            decimal R(int k) => erreur ? 1 : t.resultats[debut + k - 1];
            if (t.ResultatCadence) v.Cadence = Affecter(v.Cadence, R(1), erreur, 6, 0);
            if (t.ResultatQuantite) v.Quantite = Affecter(v.Quantite, R(2), erreur, 8, 3);
            if (t.ResultatTemps) v.Temps = Affecter(v.Temps, R(3), erreur, 2, 2);
            if (t.ResultatNombre) v.Nombre = Affecter(v.Nombre, R(4), erreur, 3, 0);
            if (t.ResultatDiviseur) v.Diviseur = Affecter(v.Diviseur, R(5), erreur, 8, 0);
            return;
        }
        var i1 = RangAbscisse(t, abscisse);
        var j = RangOrdonnee(t, ordonnee);
        var enErreur = i1 == 0 || j == 0;
        var resultat = enErreur ? 1 : t.resultats[(j - 1) * 10 + i1 - 1];
        switch (type)
        {
            case "C": v.Cadence = Affecter(v.Cadence, resultat, enErreur, 6, 0); break;
            case "Q": v.Quantite = Affecter(v.Quantite, resultat, enErreur, 8, 3); break;
            case "T": v.Temps = Affecter(v.Temps, resultat, enErreur, 2, 2); break;
            case "N": v.Nombre = Affecter(v.Nombre, resultat, enErreur, 3, 0); break;
            case "D": v.Diviseur = Affecter(v.Diviseur, resultat, enErreur, 8, 0); break;
            case "F":
                v.PrixFixe = Affecter(v.PrixFixe, resultat, enErreur, 5, 2);
                v.PrixTableau = true;
                break;
            case "P": v.PrixProportionnel = Affecter(v.PrixProportionnel, resultat, enErreur, 5, 2); break;
        }
    }

    // « 35 TNxx COMP 0 3535 / N35 Z-ADD RESULT TNxx » : en erreur, la zone n'est écrite (avec 1) que si elle vaut 0
    private static decimal Affecter(decimal zone, decimal resultat, bool erreur, int entiers, int decimales) =>
        erreur && zone != 0 ? zone : Zone(resultat, entiers, decimales);

    // Enchaînement des tableaux spéciaux d'une opération sans tableau propre. tableau(code) : premier tableau
    // « section + code » de la règle ; lire : SPLETC avec les critères de l'élément.
    public static void Enchainer(Func<string, TableauCalcul?> tableau, Action<TableauCalcul> lire, ValeursTableau v, bool cadencesFigees)
    {
        var nombre = v.Nombre;
        var cadence = v.Cadence;                                    // SAVCAD
        if (tableau("CAD") is { } cad) lire(cad);
        var cadence1 = v.Cadence;                                   // SAVCAD1
        foreach (var code in Reductions)
        {
            v.Nombre = 0;
            if (tableau(code) is { } red) lire(red);
            if (v.Nombre > 0) v.Cadence = Zone(v.Cadence * ((100 - v.Nombre) / 100), 6, 0);
            cadence1 = v.Cadence;
        }
        // SEU : le nombre n'est pas remis à 0 (celui de R05 s'applique si SEU est absent, comme le RPG)
        if (tableau("SEU") is { } seu) lire(seu);
        if (v.Nombre > 0) v.Cadence = Zone(v.Cadence * v.Nombre / 100, 6, 0);
        var cadence2 = v.Cadence;                                   // SAVCAD2
        v.Cadence = cadence2 < cadence1 ? cadence2 : cadence1;
        if (v.Cadence == 0) v.Cadence = cadence;
        cadence2 = v.Cadence;
        if (tableau("LIM") is { } lim) lire(lim);
        if (v.Cadence > 0)
        {
            var cadence3 = v.Cadence;                               // SAVCAD3
            v.Cadence = cadence3 < cadence2 ? cadence3 : cadence2;
        }
        if (v.Cadence == 0) v.Cadence = cadence;
        if (cadencesFigees) v.Cadence = cadence;
        v.Nombre = nombre;
        if (tableau("DIV") is { } div)
        {
            var diviseur = v.Diviseur;
            lire(div);
            if (v.Diviseur == 0) v.Diviseur = diviseur;
        }
        if (tableau("QTE") is { } qte)
        {
            var quantite = v.Quantite;
            lire(qte);
            if (v.Quantite == 0) v.Quantite = quantite;
        }
    }
}

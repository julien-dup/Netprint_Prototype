using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Lot S5h : tableaux de calcul des lignes (TABMAC, SPLETC de DEV100)
public class TableauxMachineS5hTests
{
    // Abscisses 100 / 200 / 300, ordonnées 10 / 20 / 30 ; résultat de la case (ordonnée j, abscisse i) = 100 × j + i
    private static TableauCalcul Grille(string type, string modeX, string modeY, bool special = false)
    {
        var t = new TableauCalcul { TypeResultat = type, modeRechercheX = modeX, modeRechercheY = modeY, Special = special };
        t.abcisses[0] = 100; t.abcisses[1] = 200; t.abcisses[2] = 300;
        t.ordonnees[0] = 10; t.ordonnees[1] = 20; t.ordonnees[2] = 30;
        for (var j = 1; j <= 3; j++)
            for (var i = 1; i <= 10; i++) t.resultats[(j - 1) * 10 + i - 1] = 100 * j + i;
        return t;
    }

    // Tableau qui donne toujours la même valeur
    private static TableauCalcul Fixe(string type, decimal valeur)
    {
        var t = new TableauCalcul { TypeResultat = type, modeRechercheX = ">", modeRechercheY = ">" };
        t.abcisses[0] = 999999; t.ordonnees[0] = 999999; t.resultats[0] = valeur;
        return t;
    }

    [Fact]
    public void Rang_abscisse_selon_le_mode()
    {
        Assert.Equal(2, TableauxMachine.RangAbscisse(Grille("C", ">", ">"), 150));
        Assert.Equal(2, TableauxMachine.RangAbscisse(Grille("C", "=", ">"), 200));
        Assert.Equal(0, TableauxMachine.RangAbscisse(Grille("C", "=", ">"), 150));
        Assert.Equal(2, TableauxMachine.RangAbscisse(Grille("C", "<", ">"), 150));
        Assert.Equal(3, TableauxMachine.RangAbscisse(Grille("C", "<", ">"), 200));   // strictement supérieure
        Assert.Equal(0, TableauxMachine.RangAbscisse(Grille("C", ">", ">"), 400));
    }

    [Fact]
    public void Rang_ordonnee_inferieure_derniere_strictement_plus_petite()
    {
        var t = Grille("C", ">", "<");
        Assert.Equal(2, TableauxMachine.RangOrdonnee(t, 25));   // 20 (Devis2017 prenait 30)
        Assert.Equal(3, TableauxMachine.RangOrdonnee(t, 50));   // les zéros suivants sont ignorés
        Assert.Equal(4, TableauxMachine.RangOrdonnee(t, 5));    // premier zéro accepté s'il est le seul < 5 (comme le RPG)
        Assert.Equal(3, TableauxMachine.RangOrdonnee(Grille("C", ">", ">"), 25));
    }

    [Fact]
    public void Lecture_normale_et_en_erreur()
    {
        var v = new ValeursTableau { Cadence = 500 };
        TableauxMachine.Lire(Grille("C", ">", "<"), 150, 25, v, false);
        Assert.Equal(202m, v.Cadence);
        TableauxMachine.Lire(Grille("C", ">", "<"), 400, 25, v, false);   // abscisse introuvable : zone non nulle gardée
        Assert.Equal(202m, v.Cadence);
        var w = new ValeursTableau();
        TableauxMachine.Lire(Grille("D", ">", "<"), 400, 25, w, false);   // zone nulle : 1
        Assert.Equal(1m, w.Diviseur);
    }

    [Fact]
    public void Tableau_special_plusieurs_resultats()
    {
        var t = Grille("", "", ">", special: true);
        t.ResultatCadence = true;
        t.ResultatDiviseur = true;
        var v = new ValeursTableau();
        TableauxMachine.Lire(t, 0, 15, v, false);
        Assert.Equal(201m, v.Cadence);     // ligne d'ordonnée 2, 1re colonne
        Assert.Equal(205m, v.Diviseur);    // 5e colonne
    }

    [Fact]
    public void Tableau_de_cadence_ignore_si_cadences_figees()
    {
        var v = new ValeursTableau { Cadence = 500 };
        TableauxMachine.Lire(Grille("C", ">", "<"), 150, 25, v, true);
        Assert.Equal(500m, v.Cadence);
    }

    private static ValeursTableau Enchainer(Dictionary<string, TableauCalcul> tableaux, bool figees = false)
    {
        var v = new ValeursTableau { Cadence = 10000, Nombre = 4 };
        TableauxMachine.Enchainer(c => tableaux.GetValueOrDefault(c), t => TableauxMachine.Lire(t, 0, 0, v, figees), v, figees);
        return v;
    }

    [Fact]
    public void Enchainement_CAD_reductions_seuil_limite()
    {
        var v = Enchainer(new()
        {
            ["CAD"] = Fixe("C", 8000), ["RED"] = Fixe("N", 10), ["R01"] = Fixe("N", 5), ["SEU"] = Fixe("N", 90),
            ["LIM"] = Fixe("C", 7000), ["DIV"] = Fixe("D", 2),
        });
        // 8 000 → −10 % : 7 200 → −5 % : 6 840 → seuil 90 % : 6 156 (plus petite) ; limite 7 000 : 6 156
        Assert.Equal(6156m, v.Cadence);
        Assert.Equal(4m, v.Nombre);        // nombre restauré
        Assert.Equal(2m, v.Diviseur);
    }

    [Fact]
    public void Enchainement_cadences_figees()
    {
        var v = Enchainer(new() { ["CAD"] = Fixe("C", 8000), ["RED"] = Fixe("N", 10) }, figees: true);
        Assert.Equal(10000m, v.Cadence);
    }

    [Fact]
    public void Enchainement_R05_sans_SEU_comme_le_RPG()
    {
        // le nombre de R05 n'est pas remis à 0 avant SEU : 10 000 → −20 % : 8 000, puis × 20 % : 1 600
        var v = Enchainer(new() { ["R05"] = Fixe("N", 20) });
        Assert.Equal(1600m, v.Cadence);
    }
}

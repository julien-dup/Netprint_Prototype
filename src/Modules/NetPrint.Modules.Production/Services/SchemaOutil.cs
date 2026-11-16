namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Schéma d'un outil (lot P3d), repris du dessin de POutil.exe (Delphi, lancé par GestionOutils ; sources introuvables, dessin
// relevé au désassemblage) ; géométrie en mm, rendue en SVG par l'écran :
//   - bande de laize utile (E) sur la hauteur du développé (F), X dans la laize, Y dans le sens du défilement (vers le bas) ;
//   - poses : laize × développement, première pose en ((laize utile − poses × centre à centre) / 2 + (centre à centre − laize
//     étiquette) / 2, (pas − avance étiquette) / 2), pas de centre à centre en X et de pas en Y ;
//   - forme de la pose (OFORME) : D rond / O ovale → ellipse ; T triangle (sommet en haut) ; C / R avec rayon → coins arrondis ;
//     sinon rectangle ; S silhouette → rectangle marqué « S » ;
//   - cotes : A (laize étiquette) et B (avance) sur la première pose, G (rayon), C (centre à centre) et D (pas) entre les deux
//     premières poses, E au-dessus de la bande, F à droite, avec la flèche du sens de défilement.
// ÉCART : POutil arrondissait chaque cote au mm entier avant de dessiner ; le schéma garde les valeurs exactes.
// =====================================================================
public static class SchemaOutil
{
    public enum FormePose { Rectangle, Ellipse, Triangle, Silhouette }

    public sealed record Pose(decimal X, decimal Y, decimal Largeur, decimal Hauteur);

    // Cote : segment fléché de (X1, Y1) à (X2, Y2), lettre en (XTexte, YTexte)
    public sealed record Cote(string Lettre, decimal X1, decimal Y1, decimal X2, decimal Y2, decimal XTexte, decimal YTexte);

    public sealed record Schema(
        decimal LaizeUtile, decimal Developpe, FormePose Forme, decimal Rayon, IReadOnlyList<Pose> Poses, IReadOnlyList<Cote> Cotes,
        decimal Marge, decimal Unite, (decimal X, decimal Y1, decimal Y2) Defilement)
    {
        // Zone visible : la bande, ses cotes à gauche / au-dessus / à droite
        public string ViewBox => FormattableString.Invariant($"{-Marge} {-Marge} {LaizeUtile + 2 * Marge + 3 * Unite} {Developpe + 2 * Marge}");
    }

    public const int PosesMaximum = 400;   // au-delà (données fausses), pas de schéma

    public static Schema? Construire(FicheOutil o)
    {
        int nL = Math.Max(1, o.PosesLaize), nD = Math.Max(1, o.PosesDeveloppement);
        if (nL * nD > PosesMaximum) return null;
        decimal h = o.Laize, l = o.Avance;
        if (h <= 0 || l <= 0) return null;
        var cac = o.CentreACentre > 0 ? o.CentreACentre : h;
        var pas = o.Pas > 0 ? o.Pas : l;
        var lu = o.LaizeUtile > 0 ? Math.Max(o.LaizeUtile, nL * cac) : nL * cac;
        var dev = o.Developpe > 0 ? Math.Max(o.Developpe, nD * pas) : nD * pas;
        var unite = Math.Max(lu, dev) / 40;          // décalages fixes de POutil (k pixels) ramenés à l'échelle du schéma
        var forme = o.Forme switch
        {
            "D" or "O" => FormePose.Ellipse,
            "T" => FormePose.Triangle,
            "S" => FormePose.Silhouette,
            _ => FormePose.Rectangle,
        };
        var rayon = o.Forme is "C" or "R" ? Math.Min(o.Rayon, Math.Min(h, l) / 2) : 0;

        var x0 = (lu - nL * cac) / 2 + (cac - h) / 2;
        var y0 = (pas - l) / 2;
        var poses = new List<Pose>();
        for (var j = 0; j < nD; j++)
            for (var i = 0; i < nL; i++)
                poses.Add(new Pose(x0 + i * cac, y0 + j * pas, h, l));

        var p = poses[0];
        var cotes = new List<Cote>
        {
            new("E", 0, -2 * unite, lu, -2 * unite, lu / 2, -2.6m * unite),
            new("A", p.X, -unite, p.X + h, -unite, p.X + h / 2, -1.2m * unite),
            new("B", -unite, p.Y, -unite, p.Y + l, -1.8m * unite, p.Y + l / 2),
            new("F", lu + unite, 0, lu + unite, dev, lu + 1.5m * unite, dev / 2),
        };
        if (rayon > 0) cotes.Add(new("G", p.X + h - rayon, p.Y + rayon, p.X + h, p.Y + rayon, p.X + h - rayon - 0.6m * unite, p.Y + rayon));
        if (nL > 1) cotes.Add(new("C", p.X + h / 2, p.Y + l / 2, p.X + h / 2 + cac, p.Y + l / 2, p.X + h / 2 + cac / 2, p.Y + l / 2 - 0.4m * unite));
        if (nD > 1) cotes.Add(new("D", p.X + h / 2, p.Y + l / 2, p.X + h / 2, p.Y + l / 2 + pas, p.X + h / 2 + 0.4m * unite, p.Y + l / 2 + pas / 2));
        return new Schema(lu, dev, forme, rayon, poses, cotes, 3 * unite, unite, (lu + 2.5m * unite, dev / 4, 3 * dev / 4));
    }
}

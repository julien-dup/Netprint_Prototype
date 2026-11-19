using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Recette du 19/11 (Dennis) : analyse du papier d'un élément, comme le cadre Papier du détail de fabrication de DEV100
// (SR141F, l. 12857-12990 ; écran DEV100FM : F0FLTT, F0FLTI « fles soit », F0NBCD, F0LBCD).
// - tours total F0FLTT = utiles + gâche variable + gâche fixe (Ntr + Ntrg) ;
// - feuilles de papier F0FLTI = F0FLTT / « coupé en » (E4NBFT, 1 si 0), arrondi à l'entier supérieur ;
// - nombre de conditionnements F0NBCD = F0FLTI / conditionnement (E4CON : 500 rames, 250 1/2 rame, 125 1/4 rame,
//   1 feuilles, 50, 100, 200, sinon « n Fles » ; 0 = 1), arrondi à l'entier supérieur.
// Papier en bobine (*IN45) : non repris (nombre de bobines selon la perte TPPERB) ; le métrage reste affiché.
// =====================================================================
public sealed record AnalysePapier(string Papier, int ToursTotal, int CoupeEn, int Feuilles, int Conditionnements,
    string LibelleConditionnement)
{
    public static AnalysePapier? De(ElementDevis e, QuantitesElement q)
    {
        var p = EtatPapier.De(e);
        if (e.SansPapier || p.SansPapier || p.Sorte == "") return null;
        var format = p.Hauteur > 0 ? $"{p.Laize:0.#} × {p.Hauteur:0.#}" : $"laize {p.Laize:0.#}";
        var prix = p.PrixAchat > 0 ? $" · {p.PrixAchat:N2} € / {p.UniteAchat}" : "";
        var provenance = ImpositionDevis.Zones(e).Provenance;
        var libelle = $"{p.Sorte}/{p.SousSorte} {p.Grammage} g {p.Coloris} · {format}{prix}{(provenance == "" ? "" : $" · provenance {provenance}")}"
            .Replace("  ", " ");
        var total = (int)decimal.Truncate(q.Ntr + q.Ntrg);
        var coupeEn = e.NbFeuilles > 0 ? e.NbFeuilles : 1;
        if (p.FeuilleOuBobine == "B" || p.Hauteur == 0) return new AnalysePapier(libelle, total, coupeEn, 0, 0, "");
        var feuilles = Plafond(total, coupeEn);
        var (diviseur, libelleCond) = Conditionnement(p.ConditionnementNumerique);
        return new AnalysePapier(libelle, total, coupeEn, feuilles, Plafond(feuilles, diviseur), libelleCond);
    }

    public static (int Diviseur, string Libelle) Conditionnement(int con) => con switch
    {
        500 => (500, "rames"),
        250 => (250, "1/2 rames"),
        125 => (125, "1/4 rames"),
        1 or <= 0 => (1, "feuilles"),
        _ => (con, $"paquets de {con} feuilles"),
    };

    private static int Plafond(int a, int b) => b <= 0 ? a : a / b + (a % b != 0 ? 1 : 0);
}

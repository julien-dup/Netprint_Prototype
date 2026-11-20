using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Recettes du 19 et du 20/11 (Dennis) : analyse du papier d'un élément, comme le cadre Papier du détail de fabrication
// de DEV100 (SR141F, l. 12840-12990 ; écran DEV100FM : F0FLUT / F0FLGV / F0FLGF / F0FLTT « Fles à rouler » et leurs
// poids F0PDUT… F0PDTT, F0FLTI « fles soit », F0NBCD, F0LBCD).
// - feuilles à rouler : utiles (E4NTRH), gâche variable (E4NTR − E4NTRH), gâche fixe (E4NTRG), total F0FLTT ; poids =
//   tours × poids de la feuille de tirage ;
// - feuilles de papier F0FLTI = F0FLTT / « coupé en » (E4NBFT, 1 si 0), arrondi à l'entier supérieur ;
// - nombre de conditionnements F0NBCD = F0FLTI / conditionnement (E4CON : 500 rames, 250 1/2 rame, 125 1/4 rame,
//   1 feuilles, sinon paquets de n ; 0 = 1), arrondi à l'entier supérieur.
// Papier en bobine (*IN45) : non repris (nombre de bobines selon la perte TPPERB) ; le métrage reste dans le cadre Calcul.
// =====================================================================
public sealed record AnalysePapier(
    string Sorte, string SousSorte, int Grammage, string Coloris, decimal Laize, decimal Hauteur, int CoupeEn,
    string Provenance, int Fournisseur, decimal PrixAchat, string UniteAchat, decimal Quantite,
    int ToursUtiles, int GacheVariable, int GacheFixe, int ToursTotal, decimal PoidsFeuille,
    int Feuilles, int Conditionnements, string LibelleConditionnement)
{
    public bool Bobine => Hauteur == 0;
    public decimal PoidsUtiles => decimal.Round(ToursUtiles * PoidsFeuille, 1);
    public decimal PoidsGacheVariable => decimal.Round(GacheVariable * PoidsFeuille, 1);
    public decimal PoidsGacheFixe => decimal.Round(GacheFixe * PoidsFeuille, 1);
    public decimal PoidsTotal => decimal.Round(ToursTotal * PoidsFeuille, 1);

    public static AnalysePapier? De(ElementDevis e, QuantitesElement q)
    {
        var p = EtatPapier.De(e);
        if (e.SansPapier || p.SansPapier || p.Sorte == "") return null;
        int utiles = (int)decimal.Truncate(q.Ntrh), avecGache = (int)decimal.Truncate(q.Ntr), fixe = (int)decimal.Truncate(q.Ntrg);
        var total = avecGache + fixe;
        var coupeEn = e.NbFeuilles > 0 ? e.NbFeuilles : 1;
        var bobine = p.FeuilleOuBobine == "B" || p.Hauteur == 0;
        var feuilles = bobine ? 0 : Plafond(total, coupeEn);
        var (diviseur, libelleCond) = Conditionnement(p.ConditionnementNumerique);
        var quantite = e.Quantite != 0 ? e.Quantite : e.devis?.Quantite ?? 0;
        return new AnalysePapier(p.Sorte, p.SousSorte, p.Grammage, p.Coloris, p.Laize, bobine ? 0 : p.Hauteur, coupeEn,
            ImpositionDevis.Zones(e).Provenance, p.Fournisseur, p.PrixAchat, p.UniteAchat, quantite,
            utiles, Math.Max(0, avecGache - utiles), fixe, total, q.Pdft,
            feuilles, bobine ? 0 : Plafond(feuilles, diviseur), bobine ? "" : libelleCond);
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

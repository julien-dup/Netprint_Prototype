using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Récapitulatif et prix remis (lot S3b-3), d'après l'écran DEV10016 de DEV100 (méthodes A et F ; DEV10015 = méthode B).
//
//   - Unité de vente E2UNIT (DEUNIT) : table 'UV' (SPAUV), diviseur TNUM ; 999999999 = forfait ; inconnue : 746.
//   - PV remis F5PVR (DEPVR) : par unité de vente ; F5PVRM (DEPVRM) : par mille plus (saisi tel quel, le mille plus du
//     pied n'est pas porté) ; total pour la quantité F5PVRQ (REC400) = DEPVR × quantité / diviseur, tronqué à 2 déc.
//   - Date du prix F5DATP (DEDTPA / M / J) : date du jour proposée si elle est vide (ECR13) ; à la validation (F9), date
//     remise à zéro si le PV remis est nul.
//   - Observation prix F5OBSP (DEOBSP).
//   - En méthode A, le PV remis ne change pas le pied (seule la méthode B relance SPRECA).
//   - F5COEF (PV remis total / PRA total V(45)) n'existe qu'en méthode B (DEV10015) : ici, coefficient indicatif
//     PV remis total / prix de revient V(31), même règle d'affichage (0 si ≥ 10), tronqué à 3 décimales.
// Saisie du total (aide du prototype, absente de DEV100) : PV par unité = total × diviseur / quantité, arrondi à 2 déc.
//
// Hypothèses automatiques (F20, fenêtre DEV10022, SPHypos) : 5 quantités au plus, % de gâche variable par quantité ;
// contrôles : quantités en double (853), % de gâche sans quantité.
// =====================================================================
public sealed record EtatRecap(string Unite, decimal PvRemis, decimal PvRemisMillePlus, int DatePrix, string Observation)
{
    public static EtatRecap De(Devis d) => new((d.uniteVente?.Id ?? "").Trim().ToUpperInvariant(), d.PVRemisEnUV, d.PVRemisMillePlus,
        EtatEntete.DateEnNombre(d.DateProposition), (d.ObservationPrix ?? "").Trim());

    public void Appliquer(Devis d, IReadOnlyList<UniteVente> unites)
    {
        if ((d.uniteVente?.Id ?? "").Trim().ToUpperInvariant() != Unite)
            d.uniteVente = unites.FirstOrDefault(u => (u.Id ?? "").Trim().ToUpperInvariant() == Unite)
                ?? new UniteVente { Id = Unite, Designation = "", DiviseurQuantite = 0 };
        d.PVRemisEnUV = PvRemis;
        d.PVRemisMillePlus = PvRemisMillePlus;
        d.DateProposition = EtatEntete.NombreEnDate(DatePrix) ?? default;
        d.ObservationPrix = Observation;
    }

    public int Differences(EtatRecap o) =>
        (Unite != o.Unite ? 1 : 0) + (PvRemis != o.PvRemis ? 1 : 0) + (PvRemisMillePlus != o.PvRemisMillePlus ? 1 : 0)
        + (DatePrix != o.DatePrix ? 1 : 0) + (Observation != o.Observation ? 1 : 0);

    // SPCHVE, SPCHHY, SPCHCO : PV remis et date du prix remis à zéro
    public EtatRecap SansPrix() => this with { PvRemis = 0, PvRemisMillePlus = 0, DatePrix = 0 };
}

// Valeurs écrites dans D5000F (règle de F9 : pas de date sans PV remis ; date vide = date du jour)
public sealed record EcritureRecap(string Unite, decimal PvRemis, decimal PvRemisMillePlus, int DatePrix, string Observation);

public sealed record HypotheseAuto(int Quantite, int Gache);

public static class RecapDevis
{
    public const decimal Forfait = 999999999m;

    private static decimal T(decimal v, int d) => CalculDev100.T(v, d);

    // REC400 : PV remis pour la quantité
    public static decimal PvRemisTotal(decimal pvRemis, decimal quantite, decimal diviseur) =>
        diviseur == Forfait ? pvRemis : diviseur == 0 ? 0 : T(T(pvRemis * quantite, 2) / diviseur, 2);

    // Inverse (aide du prototype) : PV par unité de vente pour un total saisi
    public static decimal PvRemisDepuisTotal(decimal total, decimal quantite, decimal diviseur) =>
        diviseur == Forfait ? total : quantite == 0 || diviseur == 0 ? 0 : Math.Round(total * diviseur / quantite, 2, MidpointRounding.AwayFromZero);

    // Coefficient de vente (F5COEF) : 0 si une valeur est nulle ou si le rapport atteint 10
    public static decimal Coefficient(decimal pvTotal, decimal base100)
    {
        if (pvTotal <= 0 || base100 <= 0) return 0;
        var c = pvTotal / base100;
        return c < 10 ? T(c, 3) : 0;
    }

    public static IReadOnlyList<string> Controler(EtatRecap e, IReadOnlyList<UniteVente> unites)
    {
        var erreurs = new List<string>();
        if (!unites.Any(u => (u.Id ?? "").Trim().ToUpperInvariant() == e.Unite))
            erreurs.Add($"Unité de vente « {e.Unite} » inconnue (746)");
        if (e.PvRemis < 0 || e.PvRemisMillePlus < 0) erreurs.Add("Le PV remis ne peut pas être négatif");
        return erreurs;
    }

    public static EcritureRecap Ecriture(EtatRecap e, DateTime aujourdhui)
    {
        var date = e.PvRemis == 0 ? 0 : e.DatePrix != 0 ? e.DatePrix : EtatEntete.DateEnNombre(aujourdhui);
        return new EcritureRecap(e.Unite, e.PvRemis, e.PvRemisMillePlus, date, e.Observation);
    }

    // ---------- Hypothèses automatiques (SPHypos) ----------
    public const int NombreHypothesesAuto = 5;

    public static IReadOnlyList<string> ControlerHypotheses(IReadOnlyList<int> quantites, IReadOnlyList<int> gaches)
    {
        var erreurs = new List<string>();
        var saisies = quantites.Where(q => q > 0).ToList();
        if (saisies.Count != saisies.Distinct().Count()) erreurs.Add("Quantités en double (853)");
        for (var i = 0; i < quantites.Count; i++)
        {
            if (quantites[i] < 0) erreurs.Add($"Quantité {i + 1} négative");
            if (quantites[i] <= 0 && i < gaches.Count && gaches[i] != 0) erreurs.Add($"% de gâche {i + 1} saisi sans quantité");
            if (i < gaches.Count && gaches[i] is < 0 or > 999) erreurs.Add($"% de gâche {i + 1} : 0 à 999");
        }
        return erreurs;
    }

    public static IReadOnlyList<HypotheseAuto> HypothesesAuto(IReadOnlyList<int> quantites, IReadOnlyList<int> gaches) =>
        quantites.Select((q, i) => new HypotheseAuto(q, i < gaches.Count ? gaches[i] : 0)).Where(h => h.Quantite > 0).ToList();
}

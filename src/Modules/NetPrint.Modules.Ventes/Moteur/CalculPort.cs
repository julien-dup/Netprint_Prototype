namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Port des livraisons (lot S3b-1), port de DEV100 : SPCLAD (boucle des livraisons, appelée par le pied quand le devis est
// « à livrer »), SPCPOR (poids livré, tranche, transporteur imposé ou le moins cher, montant) et SPRCTR (prix d'un barème).
// DEV100 fait foi, précision des zones RPG comprise (troncature sans (H), arrondi avec (H)).
//
// Le port n'est recalculé que si le poids à transporter a changé (arrondi au kg) depuis l'enregistrement (zone E2PDSP =
// DEPOIP) ou si une livraison a changé ; sinon les montants enregistrés sont gardés. Port « franco » seulement : en port dû
// ou avancé, le montant des livraisons est mis à 0. Le total (DP1) devient V(29) du pied, dans le PRA.
//
// Port forcé (recette du 18/11, F13 « écran du port » de DEV100, SPAFPO / DEV10018) : en franco, le montant d'une livraison
// peut être saisi à la place du barème ; le port au mille en est déduit comme au retour de F13 (DEMTP1 × 1000 / quantité
// du devis, arrondi ; 0 pour une unité « F » forfait).
// =====================================================================

// Livraison D50001 telle qu'enregistrée (Rrn : n° d'enregistrement relatif, pour la réécrire)
public sealed record LivraisonPort(
    long Rrn, int Priorite, int Bareme, string Departement, int Transporteur, decimal QuantiteLivree,
    decimal PoidsALivrer, string UnitePrix, decimal MontantPort, decimal MontantPortMillePlus, decimal PoidsPayantPour,
    decimal? PortForce = null);

// Barème transporteur B400F (dépôt, transporteur, département, tranche ; prix des barèmes 1 à 3, unité K / C / T / F)
public sealed record BaremeTransport(int Depot, int Transporteur, string Departement, int Tranche,
    decimal Prix1, decimal Prix2, decimal Prix3, string Unite, bool Actif);

// Paramètres du port d'une société : tranches de poids B300F, barèmes B400F (ordre des enregistrements), frais fixes des
// transporteurs actifs B200F (MFRIMB), option « payant pour » AA0007.SOP12, méthode de poids AA000Y.PGPRTR (6e et 7-8e car.)
// Onglet Livraison (lot S3b-1b) : noms des transporteurs actifs, départements / zones géographiques (table DP)
public sealed record ReferentielPort(
    IReadOnlyList<int> Tranches, IReadOnlyList<BaremeTransport> Baremes, IReadOnlyDictionary<int, decimal> FraisTransporteurs,
    bool PayantPour, char MethodePoids, int MajorationPoids, bool MajorationRenseignee,
    IReadOnlyDictionary<int, string>? NomsTransporteurs = null, IReadOnlyDictionary<string, string>? Departements = null)
{
    public static readonly ReferentielPort Vide = new(new int[20], [], new Dictionary<int, decimal>(), false, ' ', 0, false);

    public IReadOnlyDictionary<int, string> Transporteurs => NomsTransporteurs ?? new Dictionary<int, string>();
    public IReadOnlyDictionary<string, string> Zones => Departements ?? new Dictionary<string, string>();
}

// Données du devis lues par le calcul
public sealed record EntreesPort(
    string Enlevement,          // DECLAL : « A » = à livrer
    string TypePort,            // DEPORT : « F » = franco (seul cas où le port est calculé)
    int TransporteurDevis,      // DETRS : 0 = le moins cher pour chaque livraison
    int Fractions,              // DEFRAC (E2FRAC)
    decimal Quantite,           // DEQTED (E1QTED)
    decimal PoidsEnregistre,    // DEPOIP (E2PDSP) : poids à transporter lors de l'enregistrement
    decimal PoidsPapier,        // R(5) : somme des poids papier sans gâche (R(2))
    decimal PoidsFormatOuvert,  // R(6) avant majoration : somme des poids format ouvert (E4PTFO)
    IReadOnlyList<LivraisonPort> Livraisons,
    bool LivraisonsModifiees = false);

public sealed record ResultatPort(decimal Port, decimal PortMillePlus, bool Recalcule, decimal Poids,
    IReadOnlyList<LivraisonPort> Livraisons, IReadOnlyList<string> Anomalies);

public static class CalculPort
{
    private static decimal T(decimal v, int d) => CalculDev100.T(v, d);
    private static decimal H(decimal v, int d) => CalculDev100.H(v, d);

    public static ResultatPort Calculer(EntreesPort e, ReferentielPort r)
    {
        var anomalies = new List<string>();

        // Poids pour le port (fin de FPIED) : R(5), ou R(6) majoré si PGMETHP = '1'
        var r6 = e.PoidsFormatOuvert;
        if (r.MethodePoids == '1' && r.MajorationRenseignee) r6 = T(r6 * (1 + r.MajorationPoids / 100m), 3);
        var poids = r.MethodePoids == '1' ? r6 : e.PoidsPapier;

        // Hors « à livrer » : SPCLAD n'est pas appelé, V(29) reste à 0
        if (e.Enlevement.Trim() != "A")
            return new ResultatPort(0, 0, false, poids, e.Livraisons, anomalies);

        // SMODIF : poids arrondi au kg différent de celui enregistré, ou livraison modifiée
        var modifie = e.LivraisonsModifiees || H(e.PoidsEnregistre, 0) != H(poids, 0);

        decimal dp1 = 0, dpmp = 0;
        var resultats = new List<LivraisonPort>();
        foreach (var l in e.Livraisons)
        {
            if (l.QuantiteLivree == 0) { resultats.Add(l); continue; }     // non traitée par SPCLAD (ni comptée)
            var calc = l;
            if (modifie && e.TransporteurDevis == 0) calc = calc with { Transporteur = 0 };   // recherche du moins cher
            if (e.TypePort.Trim() == "F")
            {
                var res = Spcpor(calc, poids, e, r, anomalies);
                // Sans changement : montants, transporteur et poids enregistrés gardés (seule l'unité du barème est relue)
                calc = modifie
                    ? res
                    : res with
                    {
                        MontantPort = l.MontantPort, MontantPortMillePlus = l.MontantPortMillePlus, Transporteur = l.Transporteur,
                        PoidsALivrer = l.PoidsALivrer, PoidsPayantPour = l.PoidsPayantPour,
                    };
                if (l.PortForce is { } force) calc = Forcer(calc, force, e.Quantite);
            }
            else calc = calc with { MontantPort = 0, MontantPortMillePlus = 0 };
            dp1 += calc.MontantPort;
            dpmp += calc.MontantPortMillePlus;
            resultats.Add(calc);
        }
        return new ResultatPort(dp1, dpmp, modifie, poids, resultats, anomalies);
    }

    // Retour de F13 (SPAFPO) : E3MTPM = E3MTP1 × 1000 / E1QTED arrondi (DIV(H)), 0 si unité « F »
    private static LivraisonPort Forcer(LivraisonPort l, decimal montant, decimal quantite) => l with
    {
        MontantPort = T(montant, 2),
        MontantPortMillePlus = l.UnitePrix.Trim() == "F" || quantite == 0 ? 0 : H(T(T(montant, 2) * 1000, 6) / quantite, 2),
    };

    // SPCPOR : une livraison
    private static LivraisonPort Spcpor(LivraisonPort l, decimal poids, EntreesPort e, ReferentielPort r,
        List<string> anomalies)
    {
        // Poids livré : R × quantité livrée / quantité devisée (/ fractions)
        var w172 = T(poids * l.QuantiteLivree, 2);
        var w3pdsr = e.Quantite == 0 ? 0 : T(w172 / e.Quantite, 2);
        if (e.Fractions > 0) w3pdsr = T(w3pdsr / e.Fractions, 2);
        decimal wpoid2 = w3pdsr > 99999 ? 99999 : T(w3pdsr, 0);
        if (w3pdsr < 1) { wpoid2 = 1; w3pdsr = 1; }

        if (l.Departement.Trim() == "" || l.Bareme == 0) return l with { PoidsALivrer = T(w3pdsr, 0), PoidsPayantPour = 0 };

        var tch = r.Tranches;
        int Tranche(decimal p) { for (var x = 0; x < 20 && x < tch.Count; x++) if (tch[x] >= p) return x + 1; return 20; }
        var wtch = Tranche(wpoid2);
        var wtro = Tranche(3000);
        var dpt = l.Departement.Trim();

        var s = new Recherche();
        decimal w3pdsp = 0;
        string unite = l.UnitePrix;
        var transporteur = l.Transporteur;

        if (transporteur == 0)
        {
            // Le moins cher parmi les barèmes actifs (B400L1) du département pour la tranche
            foreach (var b in Baremes(r, dpt, wtch)) Sprctr(b, l.Bareme, w3pdsr, e.Fractions, payantPour: false, s);
            if (r.PayantPour && wtch < 20)
            {
                w3pdsp = tch[wtch - 1];
                foreach (var b in Baremes(r, dpt, wtch + 1)) Sprctr(b, l.Bareme, w3pdsp, e.Fractions, payantPour: true, s);
                if (w3pdsr < 3000)
                    foreach (var b in Baremes(r, dpt, wtro)) Sprctr(b, l.Bareme, 3000, e.Fractions, payantPour: true, s);
            }
            transporteur = s.Transporteur;
            unite = s.Unite;
        }
        else
        {
            // Transporteur imposé : son barème (B400F, actif ou non) ; CHAIN raté = enregistrement précédent gardé
            var b = Bareme(r, transporteur, dpt, wtch);
            if (b is null)
            {
                anomalies.Add($"Livraison {l.Priorite} : barème du transporteur {transporteur} introuvable pour le département {dpt}, tranche {wtch} (622)");
                return l with { PoidsALivrer = T(w3pdsr, 0), PoidsPayantPour = 0 };
            }
            unite = b.Unite;
            Sprctr(b, l.Bareme, w3pdsr, e.Fractions, payantPour: false, s);
            if (r.PayantPour && wtch < 20)
            {
                w3pdsp = tch[wtch - 1];
                b = Bareme(r, transporteur, dpt, wtch + 1) ?? b;
                unite = b.Unite;
                Sprctr(b, l.Bareme, w3pdsp, e.Fractions, payantPour: true, s);
                if (w3pdsr < 3000)
                {
                    b = Bareme(r, transporteur, dpt, wtro) ?? b;
                    unite = b.Unite;
                    Sprctr(b, l.Bareme, 3000, e.Fractions, payantPour: true, s);
                }
            }
            unite = s.Unite;
        }
        var wtbar = s.Prix;

        // Transporteur actif (B200L1) et prix trouvé, sinon port à 0
        if (!r.FraisTransporteurs.TryGetValue(transporteur, out var frais) || wtbar == 0)
        {
            anomalies.Add($"Livraison {l.Priorite} : aucun barème de transport pour le département {dpt} (622)");
            return l with { Transporteur = transporteur, UnitePrix = unite, MontantPort = 0, MontantPortMillePlus = 0,
                PoidsALivrer = T(w3pdsr, 0), PoidsPayantPour = s.PayantPour ? T(w3pdsp, 0) : 0 };
        }

        decimal wunite = unite switch { "K" => 1, "C" => 100, "T" => 1000, "F" => s.PayantPour ? w3pdsp : w3pdsr, _ => 0 };
        if (wunite == 0) wunite = 1;
        var w156 = s.PayantPour ? H(w3pdsp / wunite, 6) : T(w3pdsr / wunite, 6);
        var mtp1 = H(w156 * wtbar, 2);
        var mtpm = unite == "F" || e.Quantite == 0 ? 0 : H(T(mtp1 * 1000, 6) / e.Quantite, 2);
        mtp1 += frais;
        mtp1 = T(mtp1 * e.Fractions, 2);
        mtpm = T(mtpm * e.Fractions, 2);
        return l with
        {
            Transporteur = transporteur, UnitePrix = unite, MontantPort = mtp1, MontantPortMillePlus = mtpm,
            PoidsALivrer = T(w3pdsr, 0), PoidsPayantPour = s.PayantPour ? T(w3pdsp, 0) : 0,
        };
    }

    private sealed class Recherche
    {
        public decimal Prix, Montant;
        public int Transporteur;
        public string Unite = "";
        public bool PayantPour;
    }

    // SPRCTR : prix d'un barème pour un poids ; garde le moins cher (STMTP1)
    private static void Sprctr(BaremeTransport b, int bareme, decimal wpoids, int fractions, bool payantPour, Recherche s)
    {
        var wtbar = bareme switch { 1 => b.Prix1, 2 => b.Prix2, 3 => b.Prix3, _ => 0 };
        if (wtbar <= 0) return;
        decimal wunite = b.Unite switch { "K" => 1, "C" => 100, "T" => 1000, "F" => wpoids, _ => 0 };
        if (wunite == 0) wunite = 1;
        var w156 = H(wpoids / wunite, 6);
        var montant = T(H(w156 * wtbar, 2) * fractions, 2);
        if (montant < s.Montant || s.Montant == 0)
        {
            s.Prix = wtbar;
            s.Transporteur = b.Transporteur;
            s.Montant = montant;
            s.Unite = b.Unite;
            s.PayantPour = payantPour;
        }
    }

    // B400L1 : barèmes actifs du dépôt 1 pour le département et la tranche, dans l'ordre des enregistrements
    private static IEnumerable<BaremeTransport> Baremes(ReferentielPort r, string dpt, int tranche) =>
        r.Baremes.Where(b => b.Actif && b.Depot == 1 && b.Departement == dpt && b.Tranche == tranche);

    // B400F : barème d'un transporteur (dépôt 1)
    private static BaremeTransport? Bareme(ReferentielPort r, int transporteur, string dpt, int tranche) =>
        r.Baremes.FirstOrDefault(b => b.Depot == 1 && b.Transporteur == transporteur && b.Departement == dpt && b.Tranche == tranche);
}

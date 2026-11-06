using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Création d'un devis et élément vierge (lot S5a), d'après DEV100 :
//   - écran 0 (l. 3222-3530) : contrôles du client / prospect (SPCLI), de la catégorie et de la sous-catégorie (SPCAT),
//     du type de produit (SPPROD) ; valeurs par défaut de l'en-tête (SPPROD avec *IN21, bloc « client changé ») ;
//   - SPCRED (l. 10651) : hypothèse 1, date du jour, quantité juste et production stockée à N ;
//   - SPRECA (l. 9861) : taux du pied d'un devis qui n'en a pas encore (stockage, frais financiers, ristourne, escompte,
//     majoration des conditions de règlement, frais administratifs, manutention) ;
//   - SPAVDF (l. 6476) : valeurs par défaut d'un élément ajouté (F6 de l'écran 4) ou d'un nouveau devis.
// Le représentant, son taux, le fabricant, l'interlocuteur et la quantité juste viennent ensuite de la fiche du client
// comme pour une copie (EnteteDevis.DefautsCopie, écran 0 de DEV100).
// =====================================================================

// Valeurs par défaut du type de produit (AA0002 : société + type de produit de la catégorie + catégorie, sinon catégorie
// à blanc, comme SPPROD)
public sealed record DefautsTypeProduit
{
    // En-tête (SPPROD, création)
    public string ExemplairePli { get; init; } = "";        // VDEXPL → DEPPLI
    public string CodeHauteur { get; init; } = "";          // VDCODH → DECODH
    public int Cahiers { get; init; }                       // VDNCAH → DENCAH
    public int Carbones { get; init; }                      // VDNCAR → DENCAR
    public decimal NbPli { get; init; }                     // VDNEXP → DEPLI
    public int CarollGauche { get; init; }                  // VDCBG → DECAGL
    public string CarollGaucheOn { get; init; } = "";       // VDCGDT → DECAGD
    public int CarollDroite { get; init; }                  // VDCBD → DECADL
    public string CarollDroiteOn { get; init; } = "";       // VDCDDT → DECADD
    public int LiassesParCarnet { get; init; }              // VDNLC → DELIPC
    public int EmballagePar { get; init; }                  // VDEMB → DEEMBP
    public string Unite { get; init; } = "";                // VDUNIT → DEUNIT
    public string QuantiteSupOuMille { get; init; } = "";   // VDQTBM → DEQTBM
    // Conditions de livraison
    public string Enlevement { get; init; } = "";           // VDCLAL → DECLAL
    public string TypePort { get; init; } = "";             // VDPORT → DEPORT
    public int Transporteur { get; init; }                  // VDTRS → DETRS
    public int Lieux { get; init; }                         // VDLIEU → DELIEU
    public string TypeAdresse { get; init; } = "";          // VDLFAC → DEFAC
    public int Fractions { get; init; }                     // VDFRAC → DEFRAC
    public int Espacement { get; init; }                    // VDMOIS → DEMOIS
    public string Facturation { get; init; } = "";          // VDFATL → DEFATL
    // Élément (SPAVDF)
    public string FondPerdu { get; init; } = "";            // VDFONP → DDFOND
    public string Depassant { get; init; } = "";            // VDDG → DDDOUG
    public string SensFibres { get; init; } = "";           // VDSSFB → DDSENS
    public decimal TailleFondPerdu { get; init; }           // VDTFON → DDTFON
    public string Provenance { get; init; } = "";           // VDPROV → DDPROV
    public string FeuilleOuBobine { get; init; } = "";      // VDFOUB → DDFOUB
    public decimal TailleDepassant { get; init; }           // VDTDG → DDTDG
    public string FraisFixesMultiplies { get; init; } = ""; // VDFFXM → DDFFXX
    public string ElementIdentifiant { get; init; } = "";   // VDIDEM
    public int Identiques { get; init; }                    // VAIDEM
    public int Pages { get; init; }                         // VANBPA → DDPAGE
    public string TypePli { get; init; } = "";              // VATYPL → DDPLI
}

// Client (AA0003) ou prospect (AX00F) du nouveau devis ; conditions de règlement pour SPRECA
public sealed record TiersCreation(
    string Nom, int DateFermeture, string Qualite, string Monnaie, string ModeTransport, int Transporteur,
    decimal Ristourne, decimal Escompte, int NombreJours, int JourLe);

// Écran 0 de la création : type de devis (C client ou prospect, T devis type), tiers, catégorie, sous-catégorie, date ;
// lot S5b : n° de la fiche modèle (0 = devis vierge ; catégorie et sous-catégorie prises dans le modèle)
// Lot S5c : chemin de façonnage (EECHEF → DECHEF, contrôle 78 sur DEV066E)
public sealed record DemandeCreation(string TypeCout, int General, int Client, int Prospect, string Categorie, string SousCategorie, DateTime Date,
    int Modele = 0, string CheminFaconnage = "");

// Lectures de l'écran 0 : null = non trouvé
public sealed record DonneesCreation(
    string TypeCout, int General, int Client, int Prospect, TiersCreation? Tiers, string MonnaieSociete,
    string? TypeProduit, string LibelleCategorie, string? LibelleSousCategorie, DefautsTypeProduit? Defauts,
    bool CheminInconnu = false)
{
    public bool DevisType => TypeCout == "T";
    public bool EstProspect => !DevisType && Client == 0 && Prospect != 0;
}

// Taux du pied d'un nouveau devis (SPRECA) : paramètres de la société (AA000Z) et du tiers
public sealed record ParametresTauxPied(
    decimal FraisStockageParMois,      // CFRSTO
    decimal FraisFinanciersParMois,    // CFRFIN
    decimal FraisAdministratifs,       // CFAD
    decimal Manutention,               // CFMA
    decimal MajorationCR60,            // TFM(8)
    decimal MajorationCR90,            // TFM(9)
    decimal MajorationCR120);          // TFM(10)

public static class CreationDevis
{
    // Contrôles de l'écran 0 dans l'ordre de DEV100 (n° de message) : Erreurs bloquantes, Avertissements (15, 69 :
    // DEV100 les passe avec F19)
    // Lot S5i : copie vers une autre destination : contrôles du client ou du prospect seuls (SPCLI de l'écran 0) ; la
    // catégorie et la sous-catégorie sont celles du devis copié
    public static string? ErreurTiers(DonneesCreation d)
    {
        if (d.DevisType) return null;
        if (d.Client == 0 && d.Prospect == 0) return "Client ou prospect obligatoire (3)";
        if (d.Tiers is null) return d.EstProspect ? $"Prospect {d.Prospect} inexistant (4)" : $"Client {d.General} {d.Client} inexistant (3)";
        if (!d.EstProspect)
            return d.Tiers.DateFermeture != 0 ? "Ce client est clôturé (74)"
                : d.Tiers.Qualite is "3" or "4" ? $"Il est interdit de faire un devis pour un client de qualité {d.Tiers.Qualite} (66)" : null;
        return d.Tiers.Qualite == "3" ? "Il est interdit de faire un devis pour un prospect de qualité 3 (70)" : null;
    }

    public static (List<string> Erreurs, List<string> Avertissements) Controler(DonneesCreation d)
    {
        var erreurs = new List<string>();
        var avertissements = new List<string>();
        if (!d.DevisType)
        {
            if (d.Client == 0 && d.Prospect == 0) erreurs.Add("Client ou prospect obligatoire (3)");
            else if (d.Tiers is null) erreurs.Add(d.EstProspect ? $"Prospect {d.Prospect} inexistant (4)" : $"Client {d.General} {d.Client} inexistant (3)");
            else if (!d.EstProspect)
            {
                if (d.Tiers.DateFermeture != 0) erreurs.Add("Ce client est clôturé (74)");
                else if (d.Tiers.Qualite == "2") avertissements.Add("Attention : vous ne devez pas faire de devis pour un client de qualité 2 (15)");
                else if (d.Tiers.Qualite is "3" or "4") erreurs.Add($"Il est interdit de faire un devis pour un client de qualité {d.Tiers.Qualite} (66)");
            }
            else if (d.Tiers.Qualite == "2") avertissements.Add("Attention : vous ne devez pas faire de devis pour un prospect de qualité 2 (69)");
            else if (d.Tiers.Qualite == "3") erreurs.Add("Il est interdit de faire un devis pour un prospect de qualité 3 (70)");
            if (erreurs.Count > 0) return (erreurs, avertissements);
        }
        if (d.TypeProduit is null) erreurs.Add("Catégorie inexistante (5)");
        else if (d.LibelleSousCategorie is null) erreurs.Add("Sous-catégorie inexistante (6)");
        else if (d.CheminInconnu) erreurs.Add("Chemin de façonnage inexistant (78)");
        else if (d.Defauts is null) erreurs.Add("Paramètres du type de produit non trouvés (46)");
        return (erreurs, avertissements);
    }

    // Colonnes D5000F du nouveau devis (hors clé RSOC, RCOUT, RDEV, RVERS, RHYPO) : celles de l'écran 0, de SPCRED et
    // des valeurs par défaut du type de produit. Les autres colonnes sont à blanc ou à zéro (comme un enregistrement
    // vierge) ; l'écran 1 et les calculs les complètent à l'enregistrement.
    public static Dictionary<string, object> Entete(DonneesCreation d, string categorie, string sousCategorie, DateTime date, string profil)
    {
        var tp = d.Defauts ?? new DefautsTypeProduit();
        var v = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["RGEN"] = d.DevisType || d.EstProspect ? 0 : d.General,
            ["RCLI"] = d.DevisType || d.EstProspect ? 0 : d.Client,
            ["RPROSP"] = d.EstProspect ? d.Prospect : 0,
            ["DEDATA"] = date.Year, ["DEDATM"] = date.Month, ["DEDATJ"] = date.Day,
            ["DECAT"] = categorie, ["DESCAT"] = sousCategorie,
            ["DEPROF"] = profil.Trim().ToUpperInvariant(),
            // e1mon : monnaie du client, sinon celle de la société (prospect, devis type)
            ["DEMON"] = !d.DevisType && !d.EstProspect && d.Tiers is { Monnaie: { Length: > 0 } m } ? m : d.MonnaieSociete,
            // SPCRED : E1OPT1 (quantité juste, remplacée par celle du client) et E2OPT2 (production stockée) à N
            ["DEOPT1"] = "N", ["DEOPT2"] = "N",
            // SPPROD (*IN21)
            ["DEPPLI"] = tp.ExemplairePli, ["DECODH"] = tp.CodeHauteur, ["DENCAH"] = tp.Cahiers, ["DENCAR"] = tp.Carbones,
            ["DEPLI"] = tp.NbPli, ["DECAGL"] = tp.CarollGauche, ["DECAGD"] = tp.CarollGaucheOn, ["DECADL"] = tp.CarollDroite,
            ["DECADD"] = tp.CarollDroiteOn, ["DELIPC"] = tp.LiassesParCarnet, ["DEEMBP"] = tp.EmballagePar, ["DEUNIT"] = tp.Unite,
            ["DEQTBM"] = tp.QuantiteSupOuMille,
        };
        if (!d.DevisType)
            foreach (var (colonne, valeur) in Livraison(d, tp)) v[colonne] = valeur;
        return v;
    }

    // Conditions de livraison par défaut (SPPROD puis bloc « client changé » de l'écran 0, qui l'emporte) ; pas pour un
    // devis type (*IN11)
    public static IEnumerable<(string Colonne, object Valeur)> Livraison(DonneesCreation d, DefautsTypeProduit tp)
    {
        var t = d.Tiers;
        string port = tp.TypePort, adresse = tp.TypeAdresse, facturation = tp.Facturation, enlevement;
        int transporteur, lieux = tp.Lieux, fractions = tp.Fractions, mois = tp.Espacement;
        if (d.EstProspect)
        {
            enlevement = tp.Enlevement;
            transporteur = t is { Transporteur: > 0 } ? t.Transporteur : tp.Transporteur;
        }
        else
        {
            enlevement = t is { ModeTransport: { Length: > 0 } mt } ? mt : tp.Enlevement;
            transporteur = tp.Transporteur > 0 ? tp.Transporteur : t?.Transporteur ?? 0;
            if (enlevement == "E")
            {
                port = ""; transporteur = 0; lieux = 0; adresse = "";
            }
            if (adresse == "" && enlevement == "A")
            {
                adresse = "F"; lieux = 1; fractions = 1; port = "F";
            }
        }
        return [("DECLAL", enlevement), ("DEPORT", port), ("DETRS", transporteur), ("DELIEU", lieux), ("DEFAC", adresse),
                ("DEFRAC", fractions), ("DEMOIS", mois), ("DEFATL", facturation)];
    }

    // SPAVDF : colonnes D60001 d'un élément vierge qui ne dépendent pas de l'en-tête
    public static Dictionary<string, object> Element(DefautsTypeProduit tp) => new(StringComparer.OrdinalIgnoreCase)
    {
        ["DDFOND"] = tp.FondPerdu, ["DDDOUG"] = tp.Depassant, ["DDSENS"] = tp.SensFibres, ["DDTFON"] = tp.TailleFondPerdu,
        ["DDPROV"] = tp.Provenance, ["DDFOUB"] = tp.FeuilleOuBobine, ["DDTDG"] = tp.TailleDepassant,
        ["DDFFXX"] = tp.FraisFixesMultiplies, ["DDVIR"] = "N", ["DDCON"] = 1,
        // E4PAGE (1, ou 0 pour un type de produit 4, 5, 6) remplacé ensuite par VANBPA (modification « KMN »)
        ["DDPAGE"] = tp.Pages, ["DDPLI"] = tp.TypePli,
    };

    // SPAVDF : zones de l'élément ajouté qui viennent de l'en-tête au moment de l'ajout. Calcul de l'imposition « 4 »
    // (format fini, TPOPT1 4e caractère) : format de tirage = format fini de l'en-tête (Z-ADD 6,2 → 4,0), 1 pose.
    public sealed record AjoutElement(int Identiques, int CarollGauche, string CarollGaucheOn, int CarollDroite, string CarollDroiteOn,
        decimal? LargeurTirage, decimal? HauteurTirage, int? Poses);

    public static AjoutElement Ajout(Devis d, DefautsTypeProduit tp)
    {
        var identiques = tp.Identiques > 0 && tp.ElementIdentifiant != "O" ? tp.Identiques : d.LiasseParCarnet;
        var imposition4 = (d.typeProduit?.MethodeImposition ?? "").Trim() == "4";
        return new AjoutElement(identiques % 1000, d.CarollGauche, (d.CarollGaucheDT ?? "").Trim(), d.CarollDroite, (d.CarollDroiteDT ?? "").Trim(),
            imposition4 ? decimal.Truncate(d.formatFini?.Largeur ?? 0) % 10000 : null,
            imposition4 ? decimal.Truncate(d.formatFini?.Hauteur ?? 0) % 10000 : null,
            imposition4 ? 1 : null);
    }

    public static Dictionary<string, object> Colonnes(AjoutElement a)
    {
        var v = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["DDIDEM"] = a.Identiques, ["DDCAGL"] = a.CarollGauche, ["DDCAGD"] = a.CarollGaucheOn,
            ["DDCADL"] = a.CarollDroite, ["DDCADD"] = a.CarollDroiteOn,
        };
        if (a.LargeurTirage is { } l) v["DDLRFT"] = l;
        if (a.HauteurTirage is { } h) v["DDHAFT"] = h;
        if (a.Poses is { } p) v["DDPOSE"] = p;
        return v;
    }

    // SPRECA : taux du pied (DET…), recalculés à chaque calcul d'un nouveau devis. commission = W5TCO × 100 (A ou F) ;
    // tiers : client (CRIST, CESCOM, CNBJOU, CJOULE) ou prospect (DNBJOU, DJOULE seulement) ; devis type : ni ristourne,
    // ni escompte, ni majoration.
    public static TauxPiedEnregistres TauxPied(ParametresTauxPied p, TiersCreation? tiers, bool devisType, bool prospect,
        int fractions, int espacement, string facturation, decimal commission)
    {
        decimal stockage = 0, financiers = 0;
        if (fractions != 0)
        {
            var w30 = (fractions - 1) * espacement % 1000;                  // W30 3,0
            stockage = Zone42(Zone42(w30 * p.FraisStockageParMois) / 2);     // F5TFST 4,2
            if (facturation.Trim() == "1") financiers = Zone42(Zone42(w30 * p.FraisFinanciersParMois) / 2);
        }
        decimal ristourne = 0, escompte = 0, majoration = 0;
        if (!devisType && tiers is not null)
        {
            if (!prospect)
            {
                ristourne = tiers.Ristourne;
                escompte = tiers.Escompte;
            }
            var z = tiers.NombreJours switch
            {
                >= 120 => 10,
                90 => 9,
                60 or 45 => 8,
                30 when tiers.JourLe is 31 or 15 => 8,
                _ => 0,
            };
            majoration = z switch { 8 => p.MajorationCR60, 9 => p.MajorationCR90, 10 => p.MajorationCR120, _ => 0 };
        }
        return new TauxPiedEnregistres(Commission: commission, FraisGeneraux: 0, Ristourne: ristourne, MargeMini: 0, MargeConseillee: 0,
            MajorationReglement: majoration, Manutention: p.Manutention, FraisAdministratifs: p.FraisAdministratifs,
            FraisStockage: stockage, FraisFinanciers: financiers, Escompte: escompte, TauxHonoraires: 0, MontantHonoraires: 0);
    }

    // Zone RPG 4,2 : décimales tronquées, chiffres de gauche perdus au-delà de 99,99
    private static decimal Zone42(decimal v) => decimal.Truncate(v * 100) % 10000 / 100;
}

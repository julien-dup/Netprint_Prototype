using System.Globalization;
using NetPrint.Modules.Ventes.Donnees;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Offres de prix, lot O2 : valeurs des mots-clés d'une offre, calculées comme Offre.exe (FEN_Offre : DecodeEntete,
// PresentationLiasse, PresentationBrochure, ReqOFR020F, DecodePrix, DecodeFrais). Règles pures : les lignes lues
// (OffresDb2.LireGenerationAsync) entrent, les valeurs sortent ; ni base ni document ici.
// Écarts voulus (docs/compte-rendu-offre-o2.md) : prix d'une unité « le tout » (TNUM = 999999999) non divisé,
// civilité du contact rendue aussi quand le nom du devis est trouvé tel quel, <$DOUG> remplacé, libellés des couleurs
// sans espaces en trop, une ligne par élément même sans couleurs.
// =====================================================================
internal sealed record ContenuOffre(
    Dictionary<string, string> MotsCles,
    IReadOnlyList<IReadOnlyDictionary<string, string>> Details,
    IReadOnlyList<IReadOnlyDictionary<string, string>> Prix,
    IReadOnlyList<IReadOnlyDictionary<string, string>> Frais,
    bool PrixHorizontal);

internal static class OffreRegles
{
    public const int LeTout = 999999999;          // AA00083.TNUM d'une unité de vente forfaitaire
    public const string SansUniteSuivante = "<US>";   // marque d'une ligne de prix sans prix à l'unité suivante

    private static readonly NumberFormatInfo Francais = new()
    {
        NumberGroupSeparator = " ", NumberDecimalSeparator = ",", NumberGroupSizes = [3],
    };

    private static readonly string[] Mois =
    [
        "janvier", "février", "mars", "avril", "mai", "juin", "juillet", "août", "septembre", "octobre", "novembre", "décembre",
    ];

    // NumériqueVersChaîne(v, "9,0fs" / "7,2fs") : milliers séparés par un espace, virgule décimale
    public static string Nombre(decimal valeur, int decimales) =>
        Math.Round(valeur, decimales, MidpointRounding.AwayFromZero).ToString("N" + decimales, Francais);

    // Réel WLangage mis dans une chaîne : 210, 91.5
    public static string Reel(decimal valeur) => valeur.ToString("0.############", CultureInfo.InvariantCulture);

    public static ContenuOffre Contenu(DonneesGenerationOffre d, DateOnly aujourdhui)
    {
        var motsCles = Entete(d, aujourdhui);
        var liasse = d.Chapitres.TryGetValue("C", out var corps) && corps.Presentation == "L";
        var details = Details(d, motsCles, liasse);
        var horizontal = d.Chapitres.TryGetValue("P", out var prix) && prix.Presentation == "H";
        return new ContenuOffre(motsCles, details, Prix(d), Frais(d), horizontal);
    }

    // ---------- DecodeEntete : mots-clés du devis, du client et des textes techniques (le premier ajouté l'emporte) ----------
    public static Dictionary<string, string> Entete(DonneesGenerationOffre d, DateOnly aujourdhui)
    {
        var m = new Dictionary<string, string>();
        void Ajoute(string cle, string valeur) => m.TryAdd($"<${cle}>", valeur);
        var e = d.Entete;

        Ajoute("GDT1", aujourdhui.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));
        Ajoute("GDT2", $"{aujourdhui.Day} {Mois[aujourdhui.Month - 1]} {aujourdhui.Year}");
        Ajoute("CHFA", string.Join("\n", d.Chemin.Where(l => l != "")));
        Ajoute("ELMO", e.T("DEMON") == "E" ? "Eur" : "Frf");
        Ajoute("EDS1", e.T("DEDES1"));
        Ajoute("EDS2", e.T("DEDES2"));
        Ajoute("ELF", Reel(e.N("DELRFF")));
        var hauteur = Reel(e.N("DEHAFF"));
        switch (e.T("DECODH"))
        {
            case "M":
                Ajoute("ELCH", "mm");
                Ajoute("EHF", hauteur);
                break;
            case "P":   // hauteur en pouces : le dernier chiffre est la fraction (121 → 12"1, 120 → 12")
                Ajoute("ELCH", "  ");
                Ajoute("EHF", hauteur[..^1] + "\"" + (hauteur[^1] == '0' ? "" : hauteur[^1].ToString()));
                break;
            default:
                Ajoute("ELCH", "");
                Ajoute("EHF", hauteur);
                break;
        }
        Ajoute("ENCH", e.T("DENCAH"));
        Ajoute("ENCR", e.T("DENCAR"));
        Ajoute("ELPC", e.T("DELIPC"));
        Ajoute("ECGL", e.T("DECAGL"));
        Ajoute("ECDL", e.T("DECADL"));
        Ajoute("EEMB", e.T("DEEMBP"));
        Ajoute("ECRP", e.T("DEREPR"));
        Ajoute("ERFI", e.T("DERFIM"));
        Ajoute("EINT", e.T("DECONT"));
        Ajoute("EMDP", e.T("DEMODP"));
        Ajoute("EDEV", $"{e.E("RDEV")}/{e.E("RVERS")}");
        Ajoute("ENLL", e.T("DELIEU"));
        Ajoute("EDLL", $"{e.E("DEDSDS")}/{e.E("DEDSDA")}");
        Ajoute("ENBL", (e.E("DELIEU") * e.E("DEFRAC")).ToString());
        Ajoute("EQTE", Nombre(e.N("DEQTED"), 0));
        Ajoute("ECUV", e.T("DEUNIT"));
        Ajoute("ELUV", e.T("LIBUNITEVENTE"));
        Ajoute("EDTP", $"{e.E("DEDTPJ")}/{e.E("DEDTPM")}/{e.E("DEDTPA")}");
        Ajoute("CCGC", e.T("RGEN"));
        Ajoute("CCAC", e.T("RCLI"));
        Ajoute("CCPR", e.T("RPROSP"));
        Ajoute("EDOP", e.T("DEDOSP"));
        Ajoute("DLO", Reel(e.N("DELRFA")));
        Ajoute("DHO", Reel(e.N("DEHAFA")));
        Ajoute("EPRF", e.T("DEPROF"));
        Ajoute("3CF", Reel(e.N("DE3CFF")));
        Ajoute("EDD", $"{e.E("DEDATJ")}/{e.E("DEDATM")}/{e.E("DEDATA")}");
        Ajoute("EIA", e.T("DEINAT"));
        Ajoute("ELIA", e.T("ACNOM"));
        Ajoute("ELRP", e.T("INOM"));
        Ajoute("ELXR", e.T("INOMEX"));
        Ajoute("EMLR", e.T("IEMAIL"));
        Ajoute("ETRP", e.T("ITEL"));
        // Ville de livraison : celle du devis (D50001), sinon de l'adresse de livraison, sinon du client (plus bas)
        if (e.T("DEVILL") != "") Ajoute("EVIA", e.T("DEVILL"));
        else if (e.T("ALVILL") != "") Ajoute("EVIA", e.T("ALVILL"));
        // Département : celui du devis, sinon les 2 premiers caractères du code postal de l'adresse de livraison
        var departement = e.T("DEDEP").TrimStart('0') != "" ? e.T("DEDEP")
            : e.E("DEPRIO") > 0 ? (e.T("ALPOST").Length >= 2 ? e.T("ALPOST")[..2] : e.T("ALPOST"))
            : "";
        Ajoute("ELPR", e.T("ACNOM"));
        Ajoute("EIPR", e.T("ACINI"));
        Ajoute("ENFL", e.T("DEFRAC"));
        Ajoute("ELCA", e.T("LIBCAT"));
        Ajoute("ESC1", e.T("LIBSOUSCAT1"));
        Ajoute("ESC2", e.T("LIBSOUSCAT2"));
        Ajoute("CCIV", d.Civilite ?? "");
        Ajoute("ENOR", string.Join("\n", new[] { e.T("NOOFR1X"), e.T("NOOFR2X"), e.T("NOOFR3X"), e.T("NOOFR4X") }.Where(l => l != "")));
        Ajoute("ELCG", e.T("DECAGD") == "O" ? "Détachable" : "Non détachable");
        Ajoute("ELCD", e.T("DECADD") == "O" ? "Détachable" : "Non détachable");
        Ajoute("ETYL", e.T("DECLAL") switch { "E" => "Enlèvement", "A" => "A livrer", _ => "" });
        Ajoute("ETYP", e.T("DEPORT") switch { "F" => "Franco", "D" => "Dû", "A" => "Avancé", _ => "" });
        Ajoute("ENF", NombreDeFactures(e.T("DEFATL"), e.E("DELIEU"), e.E("DEFRAC")));
        Ajoute("EPDSE", Nombre(e.N("DEPDSE"), 2));

        if (d.Client is { } c)
        {
            Ajoute("EVIA", c.T("CVILLE"));
            Ajoute("CFJ", c.T("CFJ"));
            Ajoute("CRS", c.T("CNOM"));
            Ajoute("CRU1", c.T("CRUE1"));
            Ajoute("CRU2", c.T("CRUE2"));
            Ajoute("CCP", c.T("CPOSTA"));
            Ajoute("CVIL", c.T("CVILLE"));
            Ajoute("CTEL", c.T("CTELEP"));
            Ajoute("CFAX", c.T("CTELEC"));
            Ajoute("CECH", c.T("CNBJOU"));
            Ajoute("CLE", c.T("CJOULE"));
            Ajoute("CARR", c.T("CARRET"));
            Ajoute("CLMR", c.T("LIBREG"));
            Ajoute("CPAY", c.T("CPAYS"));
            Ajoute("LREG", ConditionsDeReglement(c.T("LIBREG"), c.E("CNBJOU"), c.E("CJOULE")));
            if (departement == "") departement = c.T("CDEPT");
        }
        Ajoute("EDPA", departement);

        if (d.Textes is { } t)
            for (var n = 1; n <= 6; n++) Ajoute($"ETT{n}", t.T($"DETXT{n}"));
        return m;
    }

    // R8 / R9 : « 1 facture » si DEFATL = T ou 2 ; lieux × fractionnements si L ou 1 ; rien sinon
    public static string NombreDeFactures(string defatl, int lieux, int fractionnements) => defatl switch
    {
        "T" or "2" => "1 facture",
        "L" or "1" => lieux * fractionnements > 1 ? $"{lieux * fractionnements} factures" : $"{lieux * fractionnements} facture",
        _ => "",
    };

    // <$LREG> : « VIREMENT à 30 jours le 15 », « … à réception », « … fin de mois » (jour 31)
    public static string ConditionsDeReglement(string mode, int jours, int jourEcheance)
    {
        var texte = mode + (jours != 0 ? $" à {jours} jours" : " à réception");
        if (jourEcheance != 0) texte += jourEcheance != 31 ? $" le {jourEcheance}" : " fin de mois";
        return texte.Trim();
    }

    // ---------- PresentationLiasse / PresentationBrochure : une ligne de <DETAIL> par élément ou par groupe ----------
    // Liasse : une ligne par élément. Brochure : les éléments de mêmes sens, sorte, sous-sorte, grammage, coloris et
    // nombres de couleurs (déjà triés ainsi) font une seule ligne, dont les pages sont additionnées.
    // Format ouvert <$DLO> / <$DHO> : s'il est à zéro sur le devis, le premier élément qui en donne un le fixe.
    public static List<IReadOnlyDictionary<string, string>> Details(DonneesGenerationOffre d, Dictionary<string, string> motsCles, bool liasse)
    {
        var details = new List<IReadOnlyDictionary<string, string>>();
        decimal largeurFinie = d.Entete.N("DELRFF"), hauteurFinie = d.Entete.N("DEHAFF");
        decimal ouvertL = d.Entete.N("DELRFA"), calculL = 0, calculH = 0;
        var elements = d.Elements;
        for (var i = 0; i < elements.Count;)
        {
            var l = elements[i];
            int pages;
            if (liasse)
            {
                pages = l.E("DDPAGE") * l.E("DDIDEM");
                i++;
            }
            else
            {
                pages = 0;
                for (; i < elements.Count && MemeGroupe(l, elements[i]); i++) pages += elements[i].E("DDIDEM") * elements[i].E("DDPAGE");
            }
            details.Add(Detail(d, l, pages, largeurFinie, hauteurFinie));

            if (ouvertL != 0) continue;
            decimal ouvertH;
            if (l.N("DDLRFA") > 0 && l.N("DDHAFA") > 0) (ouvertL, ouvertH) = (l.N("DDLRFA"), l.N("DDHAFA"));
            else if (l.N("DDLRFO") == 0 && l.T("DDPLI") != "")
            {
                // Format ouvert calculé : format fini × coefficients du type de pli (pages de l'élément en liasse,
                // du groupe en brochure ; orientation à l'italienne si la hauteur dépasse la largeur)
                var orientation = hauteurFinie > largeurFinie ? "I" : "F";
                var pagesDuPli = liasse ? l.E("DDPAGE") : pages;
                if (d.Plis.FirstOrDefault(p => p.T("RPLI") == l.T("DDPLI") && p.E("RPAGE") == pagesDuPli && p.T("RORIEN") == orientation) is { } pli)
                {
                    if (pli.E("PINF1C") != 0) calculL = largeurFinie * pli.E("PINF1C");
                    if (pli.E("PINF2C") != 0) calculH = hauteurFinie * pli.E("PINF2C");
                    if (l.N("DDTFON") != 0)
                    {
                        calculL += l.N("DDTFON") * 2 * pli.E("PINDC1");
                        calculH += l.N("DDTFON") * 2 * pli.E("PINDC2");
                    }
                }
                (ouvertL, ouvertH) = (calculL, calculH);
            }
            else (ouvertL, ouvertH) = (l.N("DDLRFO"), l.N("DDHAFO"));
            motsCles["<$DLO>"] = Reel(ouvertL);
            motsCles["<$DHO>"] = Reel(ouvertH);
        }
        return details;
    }

    private static bool MemeGroupe(LigneOffre a, LigneOffre b) =>
        a.T("DDSENS") == b.T("DDSENS") && a.T("DDSORT") == b.T("DDSORT") && a.T("DDSSOR") == b.T("DDSSOR")
        && a.E("DDGRAM") == b.E("DDGRAM") && a.T("DDCOUL") == b.T("DDCOUL") && a.E("DDCRO") == b.E("DDCRO") && a.E("DDCVO") == b.E("DDCVO");

    private static Dictionary<string, string> Detail(DonneesGenerationOffre d, LigneOffre l, int pages, decimal largeurFinie, decimal hauteurFinie)
    {
        var blanc = l.T("DDBCK") == "B";
        var couleurs = d.Couleurs.FirstOrDefault(c => c.E("RELMT") == l.E("RELMT"));
        var m = new Dictionary<string, string>
        {
            ["<$DDS>"] = l.T("DDDESI"),
            ["<$DSP>"] = l.T("DDSORT"),
            ["<$DSSP>"] = l.T("DDSSOR"),
            ["<$DSTA1>"] = l.T("LIBSTAT1"),
            ["<$DSTA2>"] = l.T("LIBSTAT2"),
            ["<$DSTA3>"] = l.T("LIBSTAT3"),
            ["<$DFB>"] = l.T("DDFOUB"),
            ["<$DBCK>"] = l.T("DDBCK"),
            ["<$DGR>"] = l.T("DDGRAM"),
            ["<$DEPAIS>"] = l.E("DDEPAIS") != 0 ? $"{l.E("DDEPAIS")} {l.T("DDUNEPAI")}".Trim() : "",
            ["<$DCL>"] = blanc ? "Blanc" : l.T("DDCOUL"),
            ["<$DLCL>"] = blanc ? "Blanc" : l.T("LIBREDCOUL"),
            ["<$DLP>"] = l.T("DDLRFP"),
            ["<$DHP>"] = l.T("DDHAFP"),
            ["<$DCRO>"] = l.T("DDCRO"),
            ["<$DCVO>"] = l.T("DDCVO"),
            ["<$DMAC>"] = l.T("DDSECT"),
            ["<$DLMC>"] = l.T("RSLB6"),
            ["<$DPOS>"] = l.T("DDPOSE"),
            ["<$DIDE>"] = l.T("DDIDEM"),
            ["<$DDCT>"] = l.T("DDSENS"),
            ["<$DDLT>"] = l.T("LIBCODETOT"),
            ["<$DLSP>"] = l.T("LIBSORTE"),
            ["<$DCSS>"] = l.T("LIBREDSSOR"),
            ["<$DLCS>"] = l.T("LIBSOUSSORTE"),
            ["<$DLCC>"] = l.T("LIBCOUL"),
            ["<$DCCR>"] = l.T("LIBCOULRECTO"),
            ["<$DCCV>"] = l.T("LIBCOULVERSO"),
            ["<$DPQD>"] = l.T("DDPQDF"),
            ["<$DCLD>"] = l.T("DDCLDF"),
            ["<$DPAG>"] = pages.ToString(),
            ["<$DOUG>"] = l.T("DDDOUG") switch { "D" => "Dépassant", "G" => "Grecquage", _ => "" },
            ["<$DLF>"] = l.N("DDLRFF") != 0 ? Reel(l.N("DDLRFF")) : largeurFinie != 0 ? Reel(largeurFinie) : "",
            ["<$DHF>"] = l.N("DDHAFF") != 0 ? Reel(l.N("DDHAFF")) : hauteurFinie != 0 ? Reel(hauteurFinie) : "",
            ["<$DIM>"] = Impression(d, l),
            ["<$DLCR>"] = couleurs is null ? "" : Couleurs(couleurs, "R"),
            ["<$DLCV>"] = couleurs is null ? "" : Couleurs(couleurs, "V"),
        };
        return m;
    }

    // ReqOFR020F : libellé d'impression selon les nombres de couleurs et les codes recto / verso, pour le type de
    // produit du devis, à défaut pour le type « * »
    private static string Impression(DonneesGenerationOffre d, LigneOffre l)
    {
        LigneOffre? Cherche(string type) => d.Impressions.FirstOrDefault(o =>
            o.T("RTYPD") == type && o.E("RCRO") == l.E("DDCRO") && o.E("RCVO") == l.E("DDCVO")
            && o.T("RCCR") == l.T("DDCCR") && o.T("RCCV") == l.T("DDCCV"));
        var trouve = Cherche(d.Entete.T("TTYPDT")) ?? Cherche("*");
        return trouve is null ? "" : $"{trouve.T("OLCLB1")} {trouve.T("OLCLB2")}".Trim();
    }

    // Libellés libres (DDLBR1-2 / DDLBV1-2) s'ils sont saisis au recto, sinon libellé et complément des 8 couleurs
    private static string Couleurs(LigneOffre c, string face)
    {
        if (c.T("DDLBR1") != "") return Joindre(c.T($"DDLB{face}1"), c.T($"DDLB{face}2"));
        return Joindre(Enumerable.Range(1, 8).SelectMany(n => new[] { c.T($"LIBCO{face}{n}"), c.T($"DDLO{face}{n}") }).ToArray());
    }

    private static string Joindre(params string[] morceaux) => string.Join(" ", morceaux.Where(s => s != ""));

    // ---------- DecodePrix : une ligne de <DETAILPRIX> par hypothèse, par quantité croissante ----------
    public static List<IReadOnlyDictionary<string, string>> Prix(DonneesGenerationOffre d)
    {
        var lignes = new List<IReadOnlyDictionary<string, string>>();
        foreach (var l in d.Prix)
        {
            decimal quantite = l.N("DEQTED"), unite = l.N("TNUM"), prix = l.N("DEPVR"), mini = l.N("DEPVM");
            var cout = l.N("DEPRA") + l.N("DEMRI") + l.N("DEMFF") + l.N("DEMFS") + l.N("DEMFA") + l.N("DEMFMA");
            // Unité « le tout » (code LT ou TNUM = 999999999) : le prix est déjà celui de la quantité
            var leTout = l.T("DEUNIT") == "LT" || unite == LeTout;
            decimal Total(decimal unitaire) => leTout ? unitaire : unite == 0 ? 0 : unitaire * quantite / unite;
            var m = new Dictionary<string, string>
            {
                ["<$EQTE>"] = Nombre(quantite, 0),
                ["<$EPXU>"] = Nombre(prix, 2),
                ["<$EPXQ>"] = Nombre(Total(prix), 2),
                ["<$EB1U>"] = Nombre(leTout ? cout : quantite == 0 ? 0 : cout / quantite * unite, 0),
                ["<$EPMU>"] = Nombre(Total(mini), 2),
                ["<$EPXM>"] = Nombre(l.N("DEPVRM"), 2),
                ["<$EB1Q>"] = Nombre(cout, 0),
                ["<$EPMQ>"] = Nombre(mini, 2),
                ["<$ECUV>"] = l.T("DEUNIT"),
                ["<$ELUV>"] = l.T("LIBUV"),
                ["<$ELUS>"] = unite == LeTout ? "Le Mille" : l.T("LIBUV"),   // libellé du prix « à l'unité suivante »
                ["<$ENLL>"] = l.T("DELIEU"),
                ["<$ENBL>"] = (l.E("DELIEU") * l.E("DEFRAC")).ToString(),
                ["<$ENFL>"] = l.T("DEFRAC"),
                ["<$ENF>"] = NombreDeFactures(l.T("DEFATL"), l.E("DELIEU"), l.E("DEFRAC")),
            };
            if (Math.Round(l.N("DEPVRM"), 2, MidpointRounding.AwayFromZero) == 0) m[SansUniteSuivante] = "";
            lignes.Add(m);
        }
        return lignes;
    }

    // ---------- DecodeFrais : une ligne de <DETAILFRAIS> par frais annexe ----------
    public static List<IReadOnlyDictionary<string, string>> Frais(DonneesGenerationOffre d) =>
        d.Frais.Select(l => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>
        {
            ["<$EFRA>"] = l.T("F15DES"),
            ["<$EFPV>"] = Nombre(l.N("F15PVT"), 2),
        }).ToList();
}

using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Imposition d'un élément « feuille » (lot S3c-7), d'après SPCTR4 de DEV100 (format / imposition 14066–14420) :
//   - SPMACH : format de tirage par défaut (format maxi d'impression de la machine feuille, développement d'une roto
//     fixe dans un produit plat), format maxi du tirage (SVTML / SVTMH), contraintes techniques de la machine (bord de
//     feuille, prise de pince, fin de pression) reprises si elles sont nulles ;
//   - SPIMPF : format ouvert (+ fonds perdus, petit côté / grand côté), format maxi de tirage moins les contraintes,
//     nombre de poses maxi, deux hypothèses (largeur ouverte dans la largeur ou dans la hauteur de tirage), quatre si
//     bascule (SPPOSE, SPACT1), contrôle des poses saisies (SPCTPO), recherche du papier le plus adéquat (SPRCPA :
//     meilleure occupation de surface SPHYPO / SPCAFL parmi les papiers de la sorte, ou hypothèse la plus adéquate pour
//     le papier indiqué), hypothèses diminuées si aucun papier ne convient, papier non codé en dernier recours ;
//   - règle DEV100 de recalcul des poses : poses en largeur / hauteur remises à 0 (donc recalculées) si les poses ne
//     correspondent plus, si la bascule ou un format (fini, ouvert, tirage, papier, fond perdu) a changé ; les poses
//     calculées ne remplacent les poses saisies que si elles sont nulles ou cohérentes avec le calcul ;
//   - mode d'imposition du type de produit (AA0002.TPOPT1, 4e car.) : ' ' et '1' calcul complet ('1' : nombre de
//     feuilles au format de tirage toujours recalculé, format de tirage refendu) ; '2', '3', '4' : l'utilisateur
//     renseigne tout, seule la refente est calculée ; code papier cherché par la clé complète ;
//   - contrôles 9, 58, 59, 805, 562, 563, 1689, 1683 (dont 3e côté des étuis en mode '2'), 1719, 1738, 1739.
// Lot S3c-8 : imposition continu (SPIMPC, type de produit '2' : roto fixe, roto variable avec développement mini / maxi
// ou développements automatiques, recherche de la laize ; contrôles 39, 40, 43, 64) et devis en pouces (hauteurs
// converties en mm pour l'imposition puis remises en pouces, format de tirage converti dans l'unité de la machine).
// Lot S3c-9 : format ouvert calculé par le type de pli (SPFMOU, AA0001) quand il n'est pas saisi en plat ; il sert à
// l'imposition sans être reporté dans l'élément (comme DEV100). Erreur 10 si pli / pages / orientation absent d'AA0001
// ou format ouvert nul (l'erreur 11 de SPFMOU est écrasée par la 10 dans DEV100).
// Lot S5c : contrôles 799 (pages nulles), 1727 (fond perdu O/N), 1726 (dépassant D/G) de SPCTR4 (14013–14030), faits à
// chaque contrôle de l'élément (ControlerZonesElement), avant l'imposition.
// Les zones gardent la précision de DEV100 (troncatures aux tailles des zones RPG).
// =====================================================================

// Zones de l'élément lues / écrites par l'imposition (E9 de DEV100 ; E1 = en-tête du devis)
public sealed record ZonesImposition
{
    public decimal LargeurFini { get; set; }          // E9LRFF
    public decimal HauteurFini { get; set; }          // E9HAFF
    public decimal Cote3Fini { get; set; }            // E93CFF
    public decimal LargeurFiniDevis { get; set; }     // E1LRFF
    public decimal HauteurFiniDevis { get; set; }     // E1HAFF
    public decimal Cote3FiniDevis { get; set; }       // E13CFF
    public decimal LargeurOuvert { get; set; }        // E9LRFO (6,2)
    public decimal HauteurOuvert { get; set; }        // E9HAFO
    public decimal LargeurTirage { get; set; }        // E9LRFT (4,0)
    public decimal HauteurTirage { get; set; }        // E9HAFT (4,0)
    public decimal LargeurPapier { get; set; }        // E9LRFP (4,0)
    public decimal HauteurPapier { get; set; }        // E9HAFP (4,0)
    public int CodePapier { get; set; }               // E9PAPI (0 = à rechercher, 999999 = non codé)
    public int Poses { get; set; }                    // E9POSE
    public int PosesLargeur { get; set; }             // E9POSL
    public int PosesHauteur { get; set; }             // E9POSH
    public string TypeBascule { get; set; } = "";     // E9TYBA (1 ou 2)
    public string Sens { get; set; } = "";            // E9LOUH (L ou H)
    public int CouleursRecto { get; set; }
    public int CouleursVerso { get; set; }
    public int CouleursBascule { get; set; }          // E9CBAS
    public int PlaquesDifferentes { get; set; }
    public int CouleursDifferentes { get; set; }
    public int NbFeuilles { get; set; }               // E9NBFT : feuilles au format de tirage dans le papier
    public string FeuilleOuBobine { get; set; } = "";
    public string Sorte { get; set; } = "";
    public string SousSorte { get; set; } = "";
    public string Bck { get; set; } = "";
    public int Grammage { get; set; }
    public string Coloris { get; set; } = "";
    public string Provenance { get; set; } = "";
    public string FondPerdu { get; set; } = "";       // E9FOND (O / N)
    public decimal TailleFondPerdu { get; set; }      // E9TFON (3,1)
    public string TypePli { get; set; } = "";         // E9PLI
    public int Pages { get; set; }                    // E9PAGE (lot S3c-9, SPFMOU)
    public string Depassant { get; set; } = "";      // E9DOUG (D / G, lot S3c-9)
    public decimal TailleDepassant { get; set; }      // E9TDG (3,1)
    public int BordFeuille { get; set; }              // E9BOFL
    public int PrisePince { get; set; }               // E9PRPI
    public int FinPression { get; set; }              // E9FIPR
    public string Machine { get; set; } = "";         // E9SECT (« *** » = sans impression)

    public ZonesImposition Copie() => this with { };
}

// Paramètres de l'imposition : machine, type de produit, papiers de la sorte (B7000L8)
public sealed record ContexteImposition(
    MachineImpression? Machine, bool Plat, string TypeProduit, string CalculImposition, bool FondPerduDansBord,
    Func<string, string, IReadOnlyList<PapierCatalogue>>? Papiers, bool Pouces = false,
    Func<string, int, string, PliImposition?>? Plis = null);

public sealed record ResultatImposition(int Code, string? Message, PapierCatalogue? Papier)
{
    public bool Ok => Code == 0;
}

public static class ImpositionDevis
{
    public const int NonCode = 999999;
    private static decimal T(decimal v, int d) => CalculDev100.T(v, d);

    public static string Message(int code) => code switch
    {
        9 => "Type de pli non renseigné : le format ouvert est obligatoire (9)",
        10 => "Format ouvert non saisi et non calculable par le type de pli (pli, pages ou orientation absent de la table des plis, ou coefficient nul) : saisir le format ouvert (10)",
        12 => "Nombre de poses supérieur au nombre de poses maxi du format de tirage (12)",
        13 => "Bascule impossible avec ces formats (13)",
        28 => "Formats du papier ou de tirage trop petits : aucune pose possible (28)",
        39 => "Continu : largeur du format de tirage nulle, poses insuffisantes (39)",
        40 => "Continu : hauteur ouverte supérieure au développement maxi de la machine (40)",
        43 => "Continu : aucun développement de la machine n'est un multiple de la hauteur ouverte (43)",
        58 => "Format papier obligatoire pour un élément sans papier (58)",
        59 => "Format ouvert obligatoire pour un élément sans papier (59)",
        64 => "Continu : couleurs supérieures au nombre de groupes de la machine, un seul passage possible (64)",
        799 => "Nombre de pages obligatoire (799)",
        1726 => "Dépassant / grecquage : D, G ou à blanc (1726)",
        1727 => "Fond perdu : O ou N obligatoire (1727)",
        805 => "Nombre de poses nul (805)",
        562 => "Largeur du format de tirage nulle (562)",
        563 => "Hauteur du format de tirage nulle (563)",
        1683 => "Surface du format de tirage par pose inférieure à celle du format ouvert (1683)",
        1689 => "Format de tirage × nombre de feuilles supérieur au format papier (1689)",
        1719 => "On ne peut basculer un nombre de poses impair (1719)",
        1738 => "Plaques différentes supérieures au nombre de couleurs (1738)",
        1739 => "Couleurs différentes supérieures au nombre de couleurs (1739)",
        _ => $"Imposition refusée ({code})",
    };

    // Contrôles des zones de l'élément faits par SPCTR4 avant l'imposition (14013–14030) : 0 si correct
    public static int ControlerZonesElement(int pages, string? fondPerdu, string? depassant)
    {
        if (pages == 0) return 799;
        if ((fondPerdu ?? "").Trim() is not ("O" or "N")) return 1727;
        if ((depassant ?? "").Trim() is not ("" or "D" or "G")) return 1726;
        return 0;
    }

    // Imposition de l'élément : z = zones saisies (modifiées en place, comme l'écran de DEV100, même en cas d'erreur),
    // avant = zones de l'élément au dernier contrôle réussi (E4 de DEV100)
    public static ResultatImposition Imposer(ZonesImposition z, ZonesImposition avant, ContexteImposition c)
    {
        var k = new Calcul(z, avant, c);
        var papierAvant = z.CodePapier;
        var code = k.Executer();
        // Recette du 25/11 (Dennis) : un papier non codé (999999) choisi reste non codé, même si un papier du fichier a le
        // même format (il était remplacé par ce papier codé et sa fiche : code et prix d'achat changés)
        if (papierAvant == NonCode && z.CodePapier != NonCode && z.Sorte.Trim() != "*") z.CodePapier = NonCode;
        // Papier codé trouvé par l'imposition (E9PAPI à 0 au départ) : fiche à reprendre (SPRPAP)
        var papier = z.CodePapier != papierAvant && z.CodePapier is not (0 or NonCode)
            ? k.PapierDeCode(z.CodePapier) : null;
        return new ResultatImposition(code, code == 0 ? null : Message(code), papier);
    }

    // ---------- Élément du devis ↔ zones de l'imposition ----------
    public static ZonesImposition Zones(ElementDevis e) => new()
    {
        LargeurFini = e.formatFini?.Largeur ?? 0, HauteurFini = e.formatFini?.Hauteur ?? 0, Cote3Fini = e.formatFini?.Cote3 ?? 0,
        LargeurFiniDevis = e.devis?.formatFini?.Largeur ?? 0, HauteurFiniDevis = e.devis?.formatFini?.Hauteur ?? 0,
        Cote3FiniDevis = e.devis?.formatFini?.Cote3 ?? 0,
        LargeurOuvert = e.formatOuvert?.Largeur ?? 0, HauteurOuvert = e.formatOuvert?.Hauteur ?? 0,
        LargeurTirage = e.formatTirage?.Largeur ?? 0, HauteurTirage = e.formatTirage?.Hauteur ?? 0,
        LargeurPapier = e.support?.Format?.Largeur ?? 0, HauteurPapier = e.support?.Format?.Hauteur ?? 0,
        CodePapier = e.CodePapier, Poses = e.Poses, PosesLargeur = e.NbPoseLargeur, PosesHauteur = e.NbPoseHauteur,
        TypeBascule = (e.TypeBascule ?? "").Trim(), Sens = (e.SensPoses ?? "").Trim(),
        CouleursRecto = e.CouleursRecto, CouleursVerso = e.CouleursVerso, CouleursBascule = e.CouleursBascule,
        PlaquesDifferentes = e.PlaquesDifferentes, CouleursDifferentes = e.CouleursDifferentes, NbFeuilles = e.NbFeuilles,
        FeuilleOuBobine = (e.FeuilleOuBobine ?? "").Trim(), Sorte = (e.Sorte ?? "").Trim(), SousSorte = (e.SousSorte ?? "").Trim(),
        Bck = (e.BlancCoulCarbone ?? "").Trim(), Grammage = e.support?.grammage ?? e.Grammage,
        Coloris = (e.support?.coloris ?? e.Coloris ?? "").Trim(), Provenance = (string.IsNullOrWhiteSpace(e.support?.Provenance) ? e.Provenance ?? "" : e.support.Provenance).Trim(),
        FondPerdu = (e.FondPerdu ?? "").Trim(), TailleFondPerdu = e.TailleFondPerdu, TypePli = (e.TypePli ?? "").Trim(),
        Pages = e.Pages, Depassant = (e.Depassant ?? "").Trim(), TailleDepassant = e.TailleDepassant,
        BordFeuille = e.BordFeuille, PrisePince = e.PrisePince, FinPression = e.FinPression,
        Machine = e.SansImpression ? "***" : (e.machineImpression?.Id ?? "").Trim(),
    };

    // Zones calculées reportées dans l'élément (formats, papier, poses, refente, contraintes techniques)
    public static void Appliquer(ZonesImposition z, ElementDevis e)
    {
        if (e.formatOuvert is null || e.formatOuvert.Largeur != z.LargeurOuvert || e.formatOuvert.Hauteur != z.HauteurOuvert)
            e.formatOuvert = new FormatBase(z.LargeurOuvert, z.HauteurOuvert, FormatBase.UNITEMM);
        if (e.formatTirage is null || e.formatTirage.Largeur != z.LargeurTirage || e.formatTirage.Hauteur != z.HauteurTirage)
            e.formatTirage = new FormatBase(z.LargeurTirage, z.HauteurTirage, FormatBase.UNITEMM);
        e.support ??= new SupportDevis();
        if (e.support.Format is null || e.support.Format.Largeur != z.LargeurPapier || e.support.Format.Hauteur != z.HauteurPapier)
        {
            e.support.Format = new FormatBase(z.LargeurPapier, z.HauteurPapier, FormatBase.UNITEMM);
            e.FormatPapier = new FormatBase(z.LargeurPapier, z.HauteurPapier, FormatBase.UNITEMM);
        }
        e.CodePapier = z.CodePapier;
        e.support.NonCode = z.CodePapier == NonCode;
        e.Poses = z.Poses;
        e.NbPoseLargeur = z.PosesLargeur;
        e.NbPoseHauteur = z.PosesHauteur;
        e.TypeBascule = z.TypeBascule;
        e.SensPoses = z.Sens;
        e.NbFeuilles = z.NbFeuilles;
        // Recette du 18/11 : provenance du papier (restaurée à l'abandon des modifications)
        e.support.Provenance = z.Provenance;
        e.Provenance = z.Provenance;
        e.BordFeuille = z.BordFeuille;
        e.PrisePince = z.PrisePince;
        e.FinPression = z.FinPression;
    }

    public static ContexteImposition Contexte(ElementDevis e, Func<string, string, IReadOnlyList<PapierCatalogue>>? papiers,
        Func<string, int, string, PliImposition?>? plis = null)
    {
        var tp = e.devis?.typeProduit;
        return new ContexteImposition(e.SansImpression ? null : e.machineImpression, Precalculs.EstPlat(e.devis),
            (tp?.Id ?? "").Trim(), (tp?.MethodeImposition ?? "").Trim(), tp?.FondPerduDansBord == true, papiers,
            PoucesDevis.EstPouces(e.devis?.CodeHauteur), plis);
    }

    private sealed class Calcul(ZonesImposition z, ZonesImposition e4, ContexteImposition c)
    {
        public PapierCatalogue? PapierDeCode(int code) => PapiersDeLaCle().FirstOrDefault(p => p.Code == code);
        private readonly bool calculNbFeuilles = c.CalculImposition.Trim() == "1";     // *IN16
        private bool SaisieComplete => c.CalculImposition.Trim() is "2" or "3" or "4";

        // Zones de travail W4 (précisions de DEV100)
        private decimal w4lrff, w4haff, w4lrft, w4haft, w4lrfo, w4hafo, w4lrfp, w4hafp;
        private int w4papi, w4pose, w4posl, w4posh;
        private string w4tyba = "", w4louh = "";
        private decimal wtml, wtmh, wtml2, svtml, svtmh;
        private int wposmx;
        private int whyp1l, whyp1h, whyp2l, whyp2h, whyp1p, whyp2p;
        private int shyp1l, shyp1h, shyp2l, shyp2h, s1hp1l, s1hp1h, s1hp2l, s1hp2h;
        private int why11l, why11h, why21l, why21h, why11p, why12p, why21p, why22p;
        private decimal w4lrt1, w4hat1, w4lrt2, w4hat2, w4lrt3, w4hat3, w4lrt4, w4hat4;
        private bool in32;
        private decimal wocsur, w4socs;
        private int wnbfeu;
        private string codeDevis = "M", codeMachine = "M";                  // E1CODH, MTPOUM (lot S3c-8)
        private static decimal Pouce2(decimal zone) => PoucesDevis.Pouce2(PoucesDevis.Hau(zone));

        private IReadOnlyList<PapierCatalogue> PapiersDeLaCle()
        {
            var liste = c.Papiers?.Invoke(z.Sorte.Trim(), z.SousSorte.Trim()) ?? [];
            return [.. liste.Where(p => p.Bck.Trim() == z.Bck.Trim() && p.FeuilleOuBobine.Trim() == z.FeuilleOuBobine.Trim()
                                        && p.Grammage == z.Grammage && p.Coloris.Trim() == z.Coloris.Trim())
                .OrderBy(p => p.Laize).ThenBy(p => p.Hauteur).ThenBy(p => p.Code)];
        }

        public int Executer()
        {
            var m = c.Machine;
            var sansImpression = z.Machine.Trim() == "***";
            if (m is null && !sansImpression) return 0;            // machine inconnue : contrôlée ailleurs
            var bobine = z.FeuilleOuBobine.Trim() == "B";
            var continu = c.TypeProduit.Trim() == "2";              // RTYPD '2' : imposition continu (SPIMPC)
            codeDevis = c.Pouces ? "P" : "M";
            codeMachine = m is null ? codeDevis : PoucesDevis.Code(m.CodeHauteur);

            // ---------- SPMACH : format de tirage et format maxi ----------
            decimal tml = 0, tmh = 0;
            if (sansImpression || m is null)
            {
                tml = z.LargeurTirage; tmh = z.HauteurTirage;
                svtml = svtmh = decimal.MaxValue;
            }
            else
            {
                if (z.LargeurTirage != 0) { tml = T(z.LargeurTirage, 0); tmh = T(z.HauteurTirage, 0); }
                else if (z.LargeurPapier != 0) { tml = z.LargeurPapier; tmh = z.HauteurPapier; }
                decimal lrmx = m.FormatMaxiSupport?.Largeur ?? 0, hamx = m.FormatMaxiSupport?.Hauteur ?? 0;
                // Hauteur de tirage saisie dans une autre unité que celle de la machine : rétablie à la fin (*IN46)
                var in46 = tmh > 0 && codeDevis != codeMachine;
                var savtmh2 = tmh;
                var defaut = false;                                   // *IN30 : hauteur reprise de la machine
                switch (m.Type)
                {
                    case TypeMachineImpression.plat:
                        if (tml == 0) tml = m.FormatMaxiImpression?.Largeur ?? 0;
                        if (tmh == 0) { tmh = m.FormatMaxiImpression?.Hauteur ?? 0; defaut = true; }
                        break;
                    case TypeMachineImpression.rotoFixe when !continu:
                        if (tml == 0) tml = m.FormatMaxiImpression?.Largeur ?? 0;
                        if (tmh == 0) { tmh = m.Developpement; defaut = true; }
                        break;
                }
                // Hauteur saisie convertie dans l'unité de la machine pour les contrôles
                if (codeDevis != codeMachine && tmh > 0 && !defaut) tmh = PoucesDevis.Convertir(tmh, codeMachine);
                switch (m.Type)
                {
                    case TypeMachineImpression.plat:
                        var hors = tml > lrmx && (tml > hamx || tmh > lrmx) || tmh > hamx && (tmh > lrmx || tml > hamx);
                        if (hors && z.LargeurPapier != 0 && z.LargeurTirage == 0) { tmh = hamx; tml = lrmx; }
                        svtml = lrmx; svtmh = hamx;
                        break;
                    default:
                        svtml = lrmx; svtmh = tmh;
                        break;
                }
                // Contraintes techniques de la machine reprises si nulles ou si la machine a changé (S4SECT)
                if (z.BordFeuille == 0 && z.FinPression == 0 && z.PrisePince == 0
                    || z.Machine.Trim() != e4.Machine.Trim() && e4.Machine.Trim() != "")
                {
                    z.BordFeuille = m.BordDeFeuille; z.FinPression = m.FinDePression; z.PrisePince = m.PriseDePince;
                }
                // Format de tirage remis dans l'unité du devis
                if (!in46) { if (codeDevis != codeMachine) tmh = PoucesDevis.Convertir(tmh, codeDevis); }
                else tmh = savtmh2;
                if (m.Type == TypeMachineImpression.rotoFixe && !continu) z.HauteurTirage = tmh;
            }

            // ---------- Type de pli, format ouvert ----------
            if (c.Plat)
            {
                if (z.TypePli.Trim() == "" && (z.LargeurOuvert == 0 || z.HauteurOuvert == 0)) return 9;
            }
            else
            {
                z.LargeurOuvert = z.LargeurFiniDevis; z.HauteurOuvert = z.HauteurFiniDevis;
                if (z.LargeurFini != 0) { z.LargeurOuvert = z.LargeurFini; z.HauteurOuvert = z.HauteurFini; }
            }

            // ---------- Papier (sorte « * », mode 2 / 3 / 4) ----------
            var sansPapier = z.Sorte.Trim() == "*";
            if (sansPapier)
            {
                if (z.LargeurPapier == 0) return 58;
                if (c.Plat && c.CalculImposition.Trim() is not ("2" or "3") && (z.LargeurOuvert == 0 || z.HauteurOuvert == 0)) return 59;
                z.CodePapier = 0;
            }
            else if (SaisieComplete && z.CodePapier == 0)
            {
                var p = PapiersDeLaCle().FirstOrDefault(x => x.Laize == T(z.LargeurPapier, 0) && x.Hauteur == T(z.HauteurPapier, 0));
                z.CodePapier = p?.Code ?? NonCode;
            }

            // ---------- Imposition (14066) ----------
            w4lrff = z.LargeurFini == 0 ? z.LargeurFiniDevis : z.LargeurFini;
            w4haff = z.HauteurFini == 0 ? z.HauteurFiniDevis : z.HauteurFini;
            if (!c.Plat) { z.LargeurOuvert = w4lrff; z.HauteurOuvert = w4haff; }
            w4lrft = z.LargeurTirage; w4haft = z.HauteurTirage;
            w4lrfo = z.LargeurOuvert; w4hafo = z.HauteurOuvert;
            w4lrfp = z.LargeurPapier; w4hafp = z.HauteurPapier;
            w4papi = z.CodePapier; w4pose = z.Poses; w4posl = z.PosesLargeur; w4posh = z.PosesHauteur;
            w4tyba = z.TypeBascule.Trim(); w4louh = z.Sens.Trim();
            if (sansImpression) { tml = z.LargeurTirage; tmh = z.HauteurTirage; }
            wtml = T(tml, 1); wtmh = T(tmh, 1);
            // Devis en pouces : hauteurs converties en millimètres pour l'imposition (POUCE2)
            if (c.Pouces) { w4haft = Pouce2(w4haft); w4hafo = Pouce2(w4hafo); w4haff = Pouce2(w4haff); wtmh = Pouce2(wtmh); }

            // ---------- Imposition continu (SPIMPC) ----------
            if (continu)
            {
                var anoc = Spimpc();
                if (anoc != 0) return anoc;
                ResultatContinu();
                return Controles();
            }

            // Poses à recalculer : poses incohérentes, bascule ou formats changés (règle DEV100)
            if (z.Poses != w4posl * w4posh
                || z.CouleursBascule > 0 && e4.CouleursBascule == 0 || z.CouleursBascule == 0 && e4.CouleursBascule > 0
                || z.LargeurOuvert != e4.LargeurOuvert || z.HauteurOuvert != e4.HauteurOuvert
                || z.LargeurFiniDevis != e4.LargeurFiniDevis && e4.LargeurFiniDevis > 0
                || z.HauteurFiniDevis != e4.HauteurFiniDevis && e4.HauteurFiniDevis > 0
                || e4.LargeurFini != z.LargeurFini || e4.HauteurFini != z.HauteurFini
                || e4.LargeurTirage != z.LargeurTirage || e4.HauteurTirage != z.HauteurTirage
                || e4.LargeurPapier != z.LargeurPapier || e4.HauteurPapier != z.HauteurPapier
                || e4.TailleFondPerdu != z.TailleFondPerdu)
            {
                w4posl = 0; w4posh = 0; w4tyba = ""; w4louh = "";
            }

            if (!sansPapier)
            {
                if (w4pose == 0 || w4posl == 0 || w4posh == 0 || w4lrfp == 0 || w4lrft == 0 || w4papi == 0)
                {
                    var ano = Spimpf();
                    if (ano != 0) return ano;
                    if (z.Poses == 0
                        || z.PosesLargeur == 0 && z.Poses > 0 && z.Poses == w4pose
                        || z.CouleursBascule > 0 && z.TypeBascule.Trim() == "" && z.Poses > 0 && z.Poses == w4pose
                        || z.Poses > 0 && z.Poses != z.PosesLargeur * z.PosesHauteur && z.Poses == w4posl * w4posh)
                    {
                        z.Poses = w4pose; z.PosesLargeur = w4posl; z.PosesHauteur = w4posh;
                        z.TypeBascule = w4tyba; z.Sens = w4louh;
                    }
                    if (z.LargeurPapier == 0) z.LargeurPapier = T(w4lrfp, 0);
                    if (z.HauteurPapier == 0) z.HauteurPapier = T(w4hafp, 0);
                    if (z.CodePapier == 0) z.CodePapier = w4papi;
                    if (z.NbFeuilles == 0 || calculNbFeuilles) z.NbFeuilles = wnbfeu;
                    // Format de tirage non saisi : format papier refendu (puis format réel du tirage s'il dépasse la machine)
                    if (z.LargeurTirage == 0)
                    {
                        z.LargeurTirage = z.LargeurPapier;
                        if (z.FeuilleOuBobine.Trim() == "F") z.HauteurTirage = z.HauteurPapier;
                        else if (z.HauteurTirage == 0) z.HauteurTirage = T(w4haft, 0);
                        FormatTirageRefendu();
                    }
                }
                else
                {
                    // Recalcul du format ouvert pour contrôle (SPFMOU), fonds perdus, refente
                    if (w4lrfo == 0 && w4hafo == 0 && c.Plat && !Spfmou()) return 10;
                    if (z.FondPerdu.Trim() == "O") { w4lrfo += 2 * z.TailleFondPerdu; w4hafo += 2 * z.TailleFondPerdu; }
                    Spcafl(w4lrft, w4haft, T(w4lrfp, 0), T(w4hafp, 1), bobine);
                    z.NbFeuilles = wnbfeu;
                }
                // Devis en pouces : hauteur de tirage remise en pouces ; la hauteur ouverte des contrôles reçoit la
                // valeur en pouces par un MOVE (chiffres de gauche conservés), comme DEV100
                if (c.Pouces)
                {
                    z.HauteurTirage = PoucesDevis.Stocke(PoucesDevis.MmVersPouce(T(w4haft, 1)));
                    w4hafo = Move62(w4hafo, PoucesDevis.Stocke(PoucesDevis.MmVersPouce(T(w4hafo, 1))));
                }
            }
            return Controles();
        }

        // MOVE d'une zone à 4 chiffres dans une zone 6,2 : les 2 chiffres de gauche de la cible sont conservés
        private static decimal Move62(decimal cible, decimal source)
        {
            var chiffres = T(cible * 100, 0) % 1000000;
            return (T(chiffres / 10000, 0) * 10000 + T(source, 0) % 10000) / 100;
        }

        // ---------- Contrôles communs (feuille et continu) ----------
        private int Controles()
        {
            if (z.Poses <= 0) return 805;
            if (z.LargeurTirage == 0) return 562;
            if (z.HauteurTirage == 0) return 563;
            var mode = c.CalculImposition.Trim();
            if (mode != "1" && z.HauteurPapier > 0
                && z.LargeurTirage * z.HauteurTirage * z.NbFeuilles > z.LargeurPapier * z.HauteurPapier) return 1689;
            if (mode is "1" or "2" && z.Cote3FiniDevis == 0 && z.Cote3Fini == 0 && z.Poses > 0 && w4hafo > 0 && w4lrfo > 0
                && z.LargeurTirage * z.HauteurTirage / z.Poses / w4hafo / w4lrfo < 1) return 1683;
            if (mode == "2" && (z.Cote3FiniDevis > 0 || z.Cote3Fini > 0))
            {
                var cote3 = z.Cote3Fini > 0 ? z.Cote3Fini : z.Cote3FiniDevis;
                var surface = 2 * cote3 * (w4lrff + w4haff) + 2 * w4lrff * w4haff;
                if (surface != 0 && z.LargeurTirage * z.HauteurTirage / z.Poses / surface < 1) return 1683;
            }
            if (z.CouleursBascule > 0 && z.Poses % 2 != 0) return 1719;
            if (!c.Plat)
            {
                var totcol = z.CouleursRecto + z.CouleursVerso - z.CouleursBascule;
                if (z.PlaquesDifferentes > totcol) return 1738;
                if (z.CouleursDifferentes > totcol) return 1739;
            }
            return 0;
        }

        // E9NBFT > 1 en mode '1' : format de tirage = format papier refendu ; contrôle au format maxi de la machine
        private void FormatTirageRefendu()
        {
            if (z.NbFeuilles > 1 && calculNbFeuilles && w4lrft != 0 && w4haft != 0)
            {
                var x1 = T(z.LargeurPapier / w4lrft, 0); var y1 = T(z.HauteurPapier / w4haft, 0);
                var x2 = T(z.LargeurPapier / w4haft, 0); var y2 = T(z.HauteurPapier / w4lrft, 0);
                if (x1 * y1 == z.NbFeuilles && x1 != 0 && y1 != 0)
                {
                    z.LargeurTirage = T(z.LargeurPapier / x1, 0); z.HauteurTirage = T(z.HauteurPapier / y1, 0);
                }
                else if (x2 != 0 && y2 != 0)
                {
                    z.HauteurTirage = T(z.LargeurPapier / x2, 0); z.LargeurTirage = T(z.HauteurPapier / y2, 0);
                }
            }
            // Machine en pouces, devis en millimètres : hauteur maxi convertie (POUCE2 arrondi à l'unité)
            if (codeDevis == "M" && codeMachine == "P") svtmh = CalculDev100.H(Pouce2(svtmh), 0);
            // Format de tirage obtenu supérieur au format maxi : format réel du tirage
            decimal lt = z.LargeurTirage, ht = z.HauteurTirage;
            if (lt > svtml && lt > svtmh || ht > svtml && ht > svtmh || lt > svtml && ht > svtml || lt > svtmh && ht > svtmh)
            {
                z.LargeurTirage = T(w4lrft, 0); z.HauteurTirage = T(w4haft, 0);
            }
        }

        // ---------- SPIMPC : imposition continu (16357) ----------
        // Divisions par 0 (DEV100 s'arrêterait) : résultat 0
        private static decimal DivZ(decimal a, decimal b) => b == 0 ? 0 : a / b;
        private static int Z2(decimal v) => (int)(T(v, 0) % 100);                         // zone 2,0
        private static decimal Reste(decimal a, decimal b, int q) => T(a - q * b, 4);     // MVR dans RESTE 8,4
        private decimal Pouce2Machine(int zone) => codeMachine == "P" ? Pouce2(zone) : zone;
        private static int Dv(MachineImpression m, int x) => m.DeveloppementsAuto.Length >= x ? m.DeveloppementsAuto[x - 1] : 0;
        private static int Gx(MachineImpression m, int x) =>
            m.GroupesMaxiDeveloppement.Length >= x ? m.GroupesMaxiDeveloppement[x - 1] : 0;

        private int Spimpc()
        {
            var m = c.Machine;
            if (m is not null)
            {
                var wnbco = Z2(z.CouleursRecto + z.CouleursVerso);
                var unPassage = !m.PlusieursPassages;
                var bofl = z.BordFeuille;
                int ano;
                switch (m.Type)
                {
                    case TypeMachineImpression.rotoFixe:
                        if (wnbco > m.NombreDeGroupes && unPassage) return 64;
                        if (w4haft == 0) w4haft = Pouce2Machine(m.Developpement);
                        if (w4pose == 0)
                        {
                            if (w4lrft == 0) w4lrft = (T(w4lrfo, 0) + 2 * bofl) % 10000;
                            whyp1l = Z2(T(DivZ(w4lrft, w4lrfo), 4));
                            whyp1h = Z2(DivZ(w4haft, w4hafo));
                            if (T(DivZ(Reste(w4haft, w4hafo, whyp1h), w4hafo), 4) >= 0.99m) whyp1h = Z2(whyp1h + 1);
                            w4pose = whyp1l * whyp1h % 10000;
                        }
                        else
                        {
                            whyp1h = Z2(T(DivZ(w4haft, w4hafo), 4));
                            if (w4lrft == 0 && (ano = LargeurParPoses(bofl)) != 0) return ano;
                        }
                        break;

                    case TypeMachineImpression.rotoVariable when Dv(m, 1) == 0:
                        if (wnbco > m.NombreDeGroupes && unPassage) return 64;
                        var dvam = Pouce2Machine(m.DeveloppementMini);
                        var dvax = Pouce2Machine(m.DeveloppementMaxi);
                        if (w4pose == 0)
                        {
                            if (w4lrft == 0) w4lrft = (T(w4lrfo, 0) + 2 * bofl) % 10000;
                            whyp1l = Z2(T(DivZ(w4lrft, w4lrfo), 4));
                            if ((ano = HauteurDeveloppementMini(dvam, dvax)) != 0) return ano;
                            w4pose = whyp1l * whyp1h % 10000;
                        }
                        else
                        {
                            if ((ano = HauteurDeveloppementMini(dvam, dvax)) != 0) return ano;
                            if (w4lrft == 0 && (ano = LargeurParPoses(bofl)) != 0) return ano;
                        }
                        break;

                    case TypeMachineImpression.rotoVariable:
                        if (w4pose == 0)
                        {
                            if (w4lrft == 0) w4lrft = T(w4lrfo, 0);
                            whyp1l = Z2(T(DivZ(w4lrft, w4lrfo), 4));
                            if (w4haft == 0)
                            {
                                if ((ano = DeveloppementAuto(m, wnbco, unPassage)) != 0) return ano;
                            }
                            else
                            {
                                whyp1h = Z2(DivZ(w4haft, w4hafo));
                                var z44 = T(DivZ(Reste(w4haft, w4hafo, whyp1h), w4hafo), 4);
                                if (z44 >= 0.99m) whyp1h = Z2(whyp1h + 1);
                                else if (z44 > 0.01m) return 43;
                            }
                            w4pose = whyp1l * whyp1h % 10000;
                        }
                        else
                        {
                            // Hauteur de tirage saisie : WHYP1H n'est pas recalculé par DEV100 (valeur précédente)
                            if (w4haft == 0 && (ano = DeveloppementAuto(m, wnbco, unPassage)) != 0) return ano;
                            if (w4lrft == 0 && (ano = LargeurParPoses(bofl)) != 0) return ano;
                        }
                        break;
                }
            }

            // Papier : laize indiquée cherchée telle quelle, sinon première laize suffisante de la sorte (B7000L8)
            if (z.CodePapier == 0)
            {
                var papiers = PapiersDeLaCle();
                if (w4lrfp != 0)
                {
                    var p = papiers.FirstOrDefault(x => x.Laize == T(w4lrfp, 0) && x.Hauteur == 0);
                    z.CodePapier = p?.Code ?? NonCode;
                }
                else if (z.Provenance.Trim() == "F")
                {
                    z.CodePapier = NonCode; w4lrfp = w4lrft;
                }
                else
                {
                    var p = papiers.FirstOrDefault(x => x.Laize >= w4lrft);
                    if (p is null) { z.CodePapier = NonCode; w4lrfp = w4lrft; }
                    else { z.CodePapier = p.Code; w4lrfp = p.Laize; }
                }
            }
            return 0;
        }

        // Poses saisies, largeur de tirage nulle : poses en largeur = poses / poses en hauteur, bords de feuille ajoutés
        private int LargeurParPoses(int bofl)
        {
            whyp1l = Z2(DivZ(w4pose, whyp1h));
            w4lrft = T(w4lrfo * whyp1l, 0) % 10000;
            if (w4lrft == 0) return 39;
            w4lrft = (w4lrft + 2 * bofl) % 10000;
            return 0;
        }

        // Roto variable : hauteur de tirage = multiple de la hauteur ouverte atteignant le développement mini
        private int HauteurDeveloppementMini(decimal dvam, decimal dvax)
        {
            if (w4haft == 0)
            {
                if (w4hafo < dvam)
                {
                    whyp1h = Z2(DivZ(dvam, w4hafo));
                    if (Reste(dvam, w4hafo, whyp1h) != 0) whyp1h = Z2(whyp1h + 1);
                }
                else
                {
                    if (w4hafo > dvax) return 40;
                    whyp1h = 1;
                }
                w4haft = T(w4hafo * whyp1h, 1) % 10000;
            }
            else whyp1h = Z2(T(DivZ(w4haft, w4hafo), 4));
            return 0;
        }

        // Roto variable à développements automatiques : premier développement multiple de la hauteur ouverte (à 1 %)
        private int DeveloppementAuto(MachineImpression m, int wnbco, bool unPassage)
        {
            var in30 = true;
            var x = 1;
            decimal wtdvx = 0;
            for (; x <= 8; x++)
            {
                if (Dv(m, x) == 0) continue;
                wtdvx = Pouce2Machine(Dv(m, x));
                whyp1h = Z2(DivZ(wtdvx, w4hafo));
                var z44 = T(DivZ(Reste(wtdvx, w4hafo, whyp1h), w4hafo), 4);
                if (z44 >= 0.99m) { whyp1h = Z2(whyp1h + 1); in30 = false; }
                else if (z44 <= 0.01m) in30 = false;
                if (!in30) break;
            }
            if (in30) return 43;
            if (wnbco > Gx(m, x) && unPassage) return 64;
            w4haft = wtdvx;
            return 0;
        }

        // Zones de l'élément après SPIMPC (SPCTR4 14127–14157)
        private void ResultatContinu()
        {
            z.Poses = w4pose;
            z.LargeurOuvert = w4lrfo;
            z.LargeurTirage = T(w4lrft, 0);
            z.LargeurPapier = T(w4lrfp, 0);
            if (z.NbFeuilles == 0) z.NbFeuilles = 1;
            if (c.Pouces)
            {
                z.HauteurTirage = PoucesDevis.Stocke(PoucesDevis.MmVersPouce(T(w4haft, 1)));
                w4hafo = PoucesDevis.MmVersPouce(T(w4hafo, 1)) * 10;
            }
            else
            {
                z.HauteurTirage = T(w4haft, 0) % 10000;
                if (w4haft - T(w4haft, 0) > 0) z.HauteurTirage += 1;     // hauteur arrondie au millimètre supérieur
            }
        }

        // ---------- SPFMOU : format ouvert calculé par le type de pli (lot S3c-9) ----------
        // Faux (erreur 10) si le pli est absent d'AA0001 ou si une dimension du format ouvert est nulle
        private bool Spfmou()
        {
            var fo = FormatOuvertPli.Calculer(w4lrff, w4haff, z.TypePli, z.Pages, z.TailleFondPerdu, z.Depassant,
                z.TailleDepassant, c.Plis);
            w4lrfo = fo.Largeur; w4hafo = fo.Hauteur;
            return w4lrfo != 0 && w4hafo != 0;
        }

        // ---------- SPIMPF : imposition feuille ----------
        private int Spimpf()
        {
            var ano = SpimpfCorps();
            // FIMPO : imposition faite par le deviseur : on passe outre si tout est renseigné (refente calculée)
            if (ano != 13 && ano != 11 && ano != 10 && z.Poses > 0 && z.Poses <= wposmx && z.CodePapier > 0
                && z.LargeurTirage > 0 && z.HauteurTirage > 0)
            {
                Spcafl(z.LargeurTirage, z.HauteurTirage, z.LargeurPapier, z.HauteurPapier, z.FeuilleOuBobine.Trim() == "B");
                ano = 0;
            }
            return ano;
        }

        private int SpimpfCorps()
        {
            var bobine = z.FeuilleOuBobine.Trim() == "B";
            if (w4lrfo == 0 && w4hafo == 0 && c.Plat && !Spfmou()) return 10;   // format ouvert par le type de pli
            if (z.FondPerdu.Trim() == "O") { w4lrfo += 2 * z.TailleFondPerdu; w4hafo += 2 * z.TailleFondPerdu; }
            if (w4lrfo > w4hafo) { var z51 = T(w4lrfo, 1); w4lrfo = w4hafo; w4hafo = z51; }
            if (SaisieComplete)
            {
                // L'utilisateur renseigne tout : refente seule
                if (z.LargeurTirage > 0 && z.HauteurTirage > 0 && z.NbFeuilles == 0)
                {
                    Spcafl(z.LargeurTirage, z.HauteurTirage, z.LargeurPapier, z.HauteurPapier, bobine);
                    z.NbFeuilles = wnbfeu;
                }
                return 0;
            }
            // Format maxi de tirage moins les bords de feuille, la prise de pince et la fin de pression
            wtmh -= 2 * z.BordFeuille;
            wtml -= z.PrisePince;
            wtml2 = wtml - z.PrisePince;
            wtml -= z.FinPression;
            if (c.FondPerduDansBord && z.FondPerdu.Trim() == "O" && z.TailleFondPerdu > 0)
            {
                wtmh += 2 * z.TailleFondPerdu; wtml += 2 * z.TailleFondPerdu; wtml2 += 2 * z.TailleFondPerdu;
            }
            var wsurfo = T(w4lrfo * w4hafo, 2);
            var wsurft = T(wtml * wtmh, 2);
            if (wsurfo == 0 || w4lrfo == 0 || w4hafo == 0) return 28;
            wposmx = (int)T(T(wsurft / wsurfo, 4), 0);
            whyp1l = shyp1l = (int)T(T(wtml / w4lrfo, 4), 0);
            whyp2l = shyp2l = (int)T(T(wtmh / w4lrfo, 4), 0);
            whyp1h = shyp1h = (int)T(T(wtmh / w4hafo, 4), 0);
            whyp2h = shyp2h = (int)T(T(wtml / w4hafo, 4), 0);
            s1hp1l = s1hp1h = s1hp2l = s1hp2h = 0;
            int ano;
            if (w4posl == 0 || w4posh == 0 || w4louh == "")
            {
                if ((ano = Sppose()) != 0) return ano;
                Spctpo();
                if (!in32 && (ano = Sprcpa()) != 0) return ano;
            }
            else
            {
                if (w4louh == "L") { whyp1l = w4posl; whyp1h = w4posh; whyp2l = 0; whyp2h = 0; }
                else { whyp1l = 0; whyp1h = 0; whyp2l = w4posl; whyp2h = w4posh; }
                if ((ano = Sppose()) != 0) return ano;
                Spctpo();
                if (!in32 && (ano = Sprcpa()) != 0) return ano;
                if (w4papi == 0) { ChoisirHypotheseNonCode(hauteurBobineNulle: false); }
            }

            // Papier non trouvé : hypothèses diminuées (largeur puis hauteur), sinon papier non codé
            for (var tour = 0; tour < 10000; tour++)
            {
                if (w4posl != 0 && w4posh != 0) return 0;
                decimal wssocs = 0, wslrfp = 0, wshafp = 0, wslrft = 0, wshaft = 0;
                int wspose = 0, wsposl = 0, wsposh = 0, wsbfeu = 0, wspapi = 0;
                var wslouh = "";
                bool ind1 = false, ind2 = false, ind3 = false, ind4 = false;
                if (whyp1l > 1) { whyp1l--; ind1 = true; }
                if (whyp2l > 1) { whyp2l--; ind2 = true; }
                if ((ano = Sppose()) != 0) return ano;
                Spctpo();
                if (!in32 && (ano = Sprcpa()) != 0) return ano;
                if (w4posl != 0 && w4posh != 0)
                {
                    wssocs = T(w4socs, 4); wspose = w4pose; wsposl = w4posl; wsposh = w4posh; wslouh = w4louh;
                    wslrfp = T(w4lrfp, 0); wshafp = T(w4hafp, 1); wslrft = T(w4lrft, 0); wshaft = T(w4haft, 1);
                    wsbfeu = wnbfeu; wspapi = w4papi;
                    w4socs = 0; w4lrfp = z.LargeurPapier; w4hafp = z.HauteurPapier;
                }
                if (ind1) whyp1l++;
                if (ind2) whyp2l++;
                if (whyp1h > 1) { whyp1h--; ind3 = true; }
                if (whyp2h > 1) { whyp2h--; ind4 = true; }
                if ((ano = Sppose()) != 0) return ano;
                Spctpo();
                if (!in32 && (ano = Sprcpa()) != 0) return ano;
                void Restaurer()
                {
                    w4socs = wssocs; w4pose = wspose; w4posl = wsposl; w4posh = wsposh; w4lrfp = wslrfp; w4hafp = wshafp;
                    w4lrft = wslrft; w4haft = wshaft; wnbfeu = wsbfeu; w4papi = wspapi; w4louh = wslouh;
                }
                if (w4posl == 0 || w4posh == 0)
                {
                    if (wsposl == 0 || wsposh == 0)
                    {
                        if (ind1 && ind3 || ind2 && ind4) continue;              // GOTO DIMPO1
                        if (z.Poses == 0)
                        {
                            whyp1l = shyp1l; whyp2l = shyp2l; whyp1h = shyp1h; whyp2h = shyp2h;
                            ano = Sppose();
                            ChoisirHypotheseNonCode(hauteurBobineNulle: true);
                        }
                        else
                        {
                            whyp1l = s1hp1l; whyp2l = s1hp2l; whyp1h = s1hp1h; whyp2h = s1hp2h;
                            ano = Sppose();
                            // Imposition faite par le deviseur où l'on ne peut placer les poses : on passe outre
                            if (ano == 12 && z.Poses > 0 && z.CodePapier > 0 && z.LargeurTirage > 0 && z.HauteurTirage > 0)
                            {
                                Spcafl(w4lrft, w4haft, T(w4lrfp, 0), T(w4hafp, 1), z.FeuilleOuBobine.Trim() == "B");
                                return 0;
                            }
                            ChoisirHypotheseNonCode(hauteurBobineNulle: true);
                        }
                        return ano;
                    }
                    Restaurer();
                    return 0;
                }
                if (wsposl != 0 && wsposh != 0 && wssocs > w4socs) Restaurer();
                return 0;
            }
            return 0;
        }

        // Meilleure hypothèse retenue avec un papier non codé au format de tirage
        private void ChoisirHypotheseNonCode(bool hauteurBobineNulle)
        {
            if (z.CouleursBascule == 0)
            {
                if (whyp1p != 0 || whyp2p != 0) { if (whyp1p > whyp2p) Hyn1(); else Hyn2(); }
                w4tyba = "";
            }
            else if (why11p != 0 || why12p != 0 || why21p != 0 || why22p != 0) ChoisirBascule();
            wnbfeu = 1;
            w4papi = NonCode;
            w4lrfp = T(w4lrft, 0);
            w4hafp = !hauteurBobineNulle || z.FeuilleOuBobine.Trim() == "F" ? T(w4haft, 0) : 0;
        }

        private void ChoisirBascule()
        {
            if (why12p >= why11p && why12p >= why21p && why12p >= why22p) Hb12();
            else if (why21p >= why11p && why21p >= why22p) Hb21();
            else if (why11p >= why22p) Hb11();
            else Hb22();
        }

        // ---------- SPCTPO : contrôle des poses saisies ----------
        private void Spctpo()
        {
            in32 = false;
            if (z.Poses == 0) return;
            var trouve = z.CouleursBascule == 0
                ? whyp1p == z.Poses || whyp2p == z.Poses
                : why11p == z.Poses || why12p == z.Poses || why21p == z.Poses || why22p == z.Poses;
            if (!trouve) { in32 = true; return; }
            s1hp1l = whyp1l; s1hp2l = whyp2l; s1hp1h = whyp1h; s1hp2h = whyp2h;
        }

        // ---------- SPPOSE : nombre de poses des hypothèses ----------
        private int Sppose()
        {
            var bobine = z.FeuilleOuBobine.Trim() == "B";
            whyp1p = whyp1l * whyp1h;
            whyp2p = whyp2l * whyp2h;
            if (whyp1p == 0 && whyp2p == 0) return 28;
            if (whyp1p > wposmx) { whyp1p = 0; whyp1l = 0; whyp1h = 0; return 12; }
            if (whyp2p > wposmx) { whyp2p = 0; whyp2l = 0; whyp2h = 0; return 12; }
            if (z.CouleursBascule != 0)
            {
                if (whyp1p > 1)
                {
                    // Bascule IN12 : poses en largeur arrondies au multiple de 2 inférieur
                    why11l = whyp1l - whyp1l % 2;
                    why11p = why11l * whyp1h;
                    w4lrt1 = T(w4lrfo * why11l, 1); w4hat1 = T(w4hafo * whyp1h, 1);
                    if (w4hat1 > wtmh || w4lrt1 > wtml2) { why11p = 0; w4lrt1 = 0; w4hat1 = 0; }
                    else if (bobine) w4lrt1 += 2 * z.BordFeuille;
                    else (w4lrt1, w4hat1) = Spact1(w4lrt1, w4hat1, true);
                    // Bascule IN8 : poses en hauteur
                    why11h = whyp1h - whyp1h % 2;
                    why12p = why11h * whyp1l;
                    w4lrt2 = T(w4lrfo * whyp1l, 1); w4hat2 = T(w4hafo * why11h, 1);
                    if (w4hat2 > wtmh || w4lrt2 > wtml) { why12p = 0; w4lrt2 = 0; w4hat2 = 0; }
                    else if (bobine) w4lrt2 += 2 * z.BordFeuille;
                    else (w4lrt2, w4hat2) = Spact1(w4lrt2, w4hat2, false);
                }
                else { why11p = 0; why12p = 0; }
                if (whyp2p > 1)
                {
                    why21l = whyp2l - whyp2l % 2;
                    why21p = why21l * whyp2h;
                    w4hat3 = T(w4lrfo * why21l, 1); w4lrt3 = T(w4hafo * whyp2h, 0);
                    if (w4hat3 > wtmh || w4lrt3 > wtml) { why21p = 0; w4lrt3 = 0; w4hat3 = 0; }
                    else if (bobine) w4lrt3 += 2 * z.BordFeuille;
                    else { (w4lrt3, w4hat3) = Spact1(w4lrt3, w4hat3, false); w4lrt3 = T(w4lrt3, 0); }
                    why21h = whyp2h - whyp2h % 2;
                    why22p = why21h * whyp2l;
                    w4hat4 = T(w4lrfo * whyp2l, 1); w4lrt4 = T(w4hafo * why21h, 0);
                    if (w4hat4 > wtmh || w4lrt4 > wtml2) { why22p = 0; w4lrt4 = 0; w4hat4 = 0; }
                    else if (bobine) w4lrt4 += 2 * z.BordFeuille;
                    else { (w4lrt4, w4hat4) = Spact1(w4lrt4, w4hat4, true); w4lrt4 = T(w4lrt4, 0); }
                }
                else { why21p = 0; why22p = 0; }
                if (why11p == 0 && why12p == 0 && why21p == 0 && why22p == 0) return 13;
            }
            else
            {
                w4lrt1 = T(w4lrfo * whyp1l, 1); w4hat1 = T(w4hafo * whyp1h, 1);
                w4hat2 = T(w4lrfo * whyp2l, 1); w4lrt2 = T(w4hafo * whyp2h, 1);
                if (bobine) { w4lrt1 += 2 * z.BordFeuille; w4lrt2 += 2 * z.BordFeuille; }
                else
                {
                    (w4lrt1, w4hat1) = Spact1(w4lrt1, w4hat1, false);
                    (w4lrt2, w4hat2) = Spact1(w4lrt2, w4hat2, false);
                }
            }
            return 0;
        }

        // ---------- SPACT1 : contraintes techniques (in30 : prise de pince des deux côtés) ----------
        private (decimal Largeur, decimal Hauteur) Spact1(decimal lar, decimal hau, bool in30)
        {
            decimal bofl = z.BordFeuille, fipr = z.FinPression, prpi = z.PrisePince, tfon = z.TailleFondPerdu;
            var fond = c.FondPerduDansBord && z.FondPerdu.Trim() == "O" && tfon > 0;
            // Le grand côté reçoit les bords de feuille, l'autre la prise de pince et la fin de pression
            var largeurGrand = lar > hau;
            decimal grand = largeurGrand ? lar : hau, petit = largeurGrand ? hau : lar;
            grand += 2 * bofl;
            petit += in30 ? prpi : fipr;
            petit += prpi;
            if (fond)
            {
                grand -= 2 * Math.Min(tfon, bofl);
                if (!in30) petit -= Math.Min(tfon, fipr);
                petit -= in30 ? 2 * Math.Min(tfon, prpi) : Math.Min(tfon, prpi);
            }
            grand = T(grand, 1); petit = T(petit, 1);
            return largeurGrand ? (grand, petit) : (petit, grand);
        }

        // ---------- SPRCPA : recherche du papier ----------
        private int Sprcpa()
        {
            var bobine = z.FeuilleOuBobine.Trim() == "B";
            if (z.Provenance.Trim() == "F")
            {
                ChoisirHypotheseNonCode(hauteurBobineNulle: true);
                return 0;
            }
            var formatIndique = w4lrfp != 0 && (w4hafp != 0 && z.FeuilleOuBobine.Trim() == "F" || bobine);
            if (formatIndique)
            {
                if (w4papi != 0) Sphypo();
                else
                {
                    var p = PapiersDeLaCle().FirstOrDefault(x => x.Laize == T(w4lrfp, 0) && x.Hauteur == T(w4hafp, 0));
                    Sphypo();
                    w4papi = p?.Code ?? NonCode;
                }
                return 0;
            }
            if (w4papi != NonCode)
            {
                // Boucle sur les papiers de la sorte : celui qui occasionne le moins de perte
                decimal socsur = 0;
                w4socs = 0;
                int wwpose = 0, wwposl = 0, wwposh = 0, wwnbft = 0;
                string wwtyba = "", wwlouh = "";
                decimal wwlrfp = 0, wwhafp = 0, wwlrft = 0, wwhaft = 0;
                PapierCatalogue? wwpapier = null;
                foreach (var p in PapiersDeLaCle())
                {
                    if (p.Utilisable.Trim() == "N") continue;
                    w4lrfp = p.Laize; w4hafp = p.Hauteur;
                    Sphypo();
                    if (wocsur > socsur)
                    {
                        socsur = wocsur;
                        wwpose = w4pose; wwposl = w4posl; wwposh = w4posh; wwtyba = w4tyba; wwlouh = w4louh; wwnbft = wnbfeu;
                        wwpapier = p; wwlrfp = w4lrfp; wwhafp = T(w4hafp, 1); wwlrft = T(w4lrft, 0); wwhaft = T(w4haft, 1);
                    }
                    else { w4lrfp = 0; w4hafp = 0; w4louh = ""; }
                }
                if (wwpose != 0)
                {
                    w4socs = socsur; w4pose = wwpose; w4posl = wwposl; w4posh = wwposh; w4tyba = wwtyba; w4louh = wwlouh;
                    w4lrfp = wwlrfp; w4hafp = wwhafp; w4papi = wwpapier!.Code; w4lrft = wwlrft; w4haft = wwhaft; wnbfeu = wwnbft;
                }
                return 0;
            }
            // Papier non codé : format maxi de tirage
            w4lrfp = T(wtml, 0); w4hafp = T(wtmh, 0);
            Sphypo();
            return 0;
        }

        // ---------- SPHYPO : meilleure hypothèse pour le papier ----------
        private (decimal Lpm, decimal Hpm) FormatHypothese(decimal lrt, decimal hat) =>
            z.LargeurTirage > 0 && z.HauteurTirage > 0 ? (T(w4lrft, 1), T(w4haft, 1)) : (T(lrt, 1), T(hat, 1));

        private (decimal Occupation, int Feuilles) Occupation(int poses, decimal lrt, decimal hat)
        {
            if (poses == 0 || z.Poses != 0 && z.Poses != poses) return (0, 0);
            var (lpm, hpm) = FormatHypothese(lrt, hat);
            Spcafl(lpm, hpm, T(w4lrfp, 0), T(w4hafp, 1), z.FeuilleOuBobine.Trim() == "B");
            return (T(poses * wocsur, 4), wnbfeu);
        }

        private void Sphypo()
        {
            if (z.CouleursBascule == 0)
            {
                var (o1, n1) = Occupation(whyp1p, w4lrt1, w4hat1);
                var (o2, n2) = Occupation(whyp2p, w4lrt2, w4hat2);
                if (o1 == 0 && o2 == 0) return;
                w4tyba = "";
                if (o1 > o2 || o1 == o2 && n2 > n1) { Hyn1(); wnbfeu = n1; wocsur = o1; }
                else { Hyn2(); wnbfeu = n2; wocsur = o2; }
                return;
            }
            var (b1, f1) = Occupation(why11p, w4lrt1, w4hat1);
            var (b2, f2) = Occupation(why12p, w4lrt2, w4hat2);
            var (b3, f3) = Occupation(why21p, w4lrt3, w4hat3);
            var (b4, f4) = Occupation(why22p, w4lrt4, w4hat4);
            if (b1 == 0 && b2 == 0 && b3 == 0 && b4 == 0) { wocsur = 0; wnbfeu = 0; return; }
            if (why12p >= why11p && why12p >= why21p && why12p >= why22p && b2 > 0 || b2 > b1 && b2 > b3 && b2 > b4)
            { Hb12(); wnbfeu = f2; wocsur = b2; return; }
            if (why21p >= why11p && why21p >= why22p && b3 > 0 || b3 > b1 && b3 > b4)
            { Hb21(); wnbfeu = f3; wocsur = b3; return; }
            if (why11p >= why22p && b1 > 0 || b1 > b4) { Hb11(); wnbfeu = f1; wocsur = b1; return; }
            if (b4 > 0) { Hb22(); wnbfeu = f4; wocsur = b4; }
        }

        // ---------- SPCAFL : occupation de surface et refente ----------
        private void Spcafl(decimal lpm, decimal hpm, decimal w2lrfp, decimal w2hafp, bool bobine)
        {
            lpm = T(lpm, 1); hpm = T(hpm, 1); w2lrfp = T(w2lrfp, 0); w2hafp = T(w2hafp, 1);
            wocsur = 0; wnbfeu = 0;
            if (bobine)
            {
                if (w2lrfp >= lpm) { wocsur = 1; wnbfeu = 1; }
                return;
            }
            if (lpm == 0 || hpm == 0) return;
            var f1 = T(w2lrfp / lpm, 0) * T(w2hafp / hpm, 0);
            var f2 = T(w2lrfp / hpm, 0) * T(w2hafp / lpm, 0);
            if (f1 == 0 && f2 == 0) return;
            if (f2 > f1) f1 = f2;
            if (w2lrfp == 0 || w2hafp == 0) return;
            var z154 = T(T(f1 * lpm * hpm / w2lrfp, 4) / w2hafp, 4);
            if (z154 <= 1) { wocsur = z154; wnbfeu = (int)f1; }
        }

        // ---------- Hypothèses retenues ----------
        private void Hyn1() { w4pose = whyp1p; w4posl = whyp1l; w4posh = whyp1h; w4lrft = T(w4lrt1, 0); w4haft = T(w4hat1, 1); w4louh = "L"; }
        private void Hyn2() { w4pose = whyp2p; w4posl = whyp2l; w4posh = whyp2h; w4lrft = T(w4lrt2, 0); w4haft = T(w4hat2, 1); w4louh = "H"; }
        private void Hb12() { w4pose = why12p; w4posl = whyp1l; w4posh = why11h; w4tyba = "1"; w4louh = "L"; w4lrft = T(w4lrt2, 0); w4haft = T(w4hat2, 1); }
        private void Hb21() { w4pose = why21p; w4posl = why21l; w4posh = whyp2h; w4tyba = "1"; w4louh = "H"; w4lrft = T(w4lrt3, 0); w4haft = T(w4hat3, 1); }
        private void Hb11() { w4pose = why11p; w4posl = why11l; w4posh = whyp1h; w4tyba = "2"; w4louh = "L"; w4lrft = T(w4lrt1, 0); w4haft = T(w4hat1, 1); }
        private void Hb22() { w4pose = why22p; w4posl = whyp2l; w4posh = why21h; w4tyba = "2"; w4louh = "H"; w4lrft = T(w4lrt4, 0); w4haft = T(w4hat4, 1); }
    }
}

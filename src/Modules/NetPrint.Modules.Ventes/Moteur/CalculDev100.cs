using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Calcul des quantités et des lignes de fabrication, porté DIRECTEMENT du RPG DEV100 (lot S2b), qui fait foi :
//   CALNTR (l. 11892) : tours, mille plus, métrage, surfaces et poids par format d'un élément ;
//   cumul E9 (l. 4871) : totaux du devis, utilisés par les lignes de prépresse (31) et de façonnage (32) ;
//   SPPROP (l. 12499) : base de calcul d'une ligne ;
//   CALO / CALM / CALS (l. 12220, 12322, 12410) : résultat et valeur d'une opération, d'une matière, d'une sous-traitance ;
//   SPPIED / SPUACH / STO141B (lot S2c) : poids acheté et valeur du papier.
// Remplace, pour le recalcul, CalculeBases / CalculeResultat / Valeur du modèle Devis2017, qui s'en écartaient :
// gâche variable arrondie au-dessus au lieu d'être tronquée, gâche progressive ignorée, résultats et valeurs
// arrondis au lieu d'être tronqués, sous-traitances non codées non calculées.
// La précision des zones RPG est respectée (troncature à chaque opération sans (H), arrondi avec MULT(H)).
// Devis en pouces (lot S3c-8) : hauteurs converties en mm (poucetomm) pour les surfaces, poids et métrages (CALNTR,
// SPPROP mètre linéaire de l'en-tête).
// Lot S3c-9 : format ouvert non saisi en plat calculé par le type de pli (SPFMOU) ; comme DEV100, sa hauteur (en mm)
// repasse par poucetomm dans un devis en pouces.
// Non porté : le poids papier à gâche fixe nulle selon les plaques (E9NTGG).
// =====================================================================
public sealed class QuantitesElement
{
    public decimal Ntrh, Ntr, Ntrg, Ntrm, Nml, Nmla;
    public decimal Sufo, Suft, Sufp, Pdff, Pdfo, Pdft, Pdfp;
    public decimal Stfo, Smfo, Ptfo, Pmfo, Stft, Smft, Ptft, Pmft, Stfp, Smfp, Ptfp, Pmfp;
    public decimal Pdsp;
    public bool SansPapier;
    public bool FormatOuvertNonCalcule;

    public static readonly QuantitesElement Vide = new();

    public QuantitesElement Copie() => (QuantitesElement)MemberwiseClone();
}

// ValeurMp (lot S5d) : valeur mille plus d'une matière ou d'une sous-traitance (cumul VM(5) / VM(6) de SPPIED)
// ResultatMp : résultat du mille plus (TNRSM2, 5 décimales). En base, DDRSMP (10,3) partage les octets de TNRSM2 (10,5) :
// DDRSMP = TNRSM2 × 100 (voir EnregistrementDevisDb2 et ChargementDevisDb2, recette du 26/11, devis 15458)
public sealed record ResultatLigne(decimal Base, decimal BaseMp, decimal Resultat, decimal ResultatMp, decimal Valeur, decimal ValeurMp = 0);

// Papier d'un élément (SPPIED) : poids avec gâche (R1), sans gâche (R2), acheté (R3), valeur utilisée (V1) et achetée (V2).
// Compte : le papier entre dans le PRA (V(4)) ; il n'y entre pas s'il est fourni par le client (provenance C).
// Entrées du pied (sommes du devis calculées par DEV100 et taux). Tfm : coefficients de la société (AA000Z), indices
// 0 à 9 = TFM(1) à TFM(10) : FG papier, FG main d'œuvre, FG machine, FG sous-traitance, FG matière, PV mini, PV conseillé,
// majorations 60, 90, 120 jours.
public sealed record EntreesPied(string Methode, decimal Port, decimal Papier, decimal PapierFraisGeneraux, decimal Matieres,
    decimal SousTraitance, decimal Machine, decimal MainOeuvre, decimal Ateliers, decimal PoidsAchete, decimal[] Tfm,
    TauxPiedEnregistres Taux, decimal Quantite, decimal DiviseurUniteVente, EntreesMillePlus? MillePlus = null,
    EntreesMethodesPied? Methodes = null);       // lot S5f : données des méthodes B et C (MethodesPied.Entrees)

// Lot S5d : cumuls mille plus du pied (VM de DEV100, SPPIED) : port VM(29), papier VM(4) et sa base de frais généraux
// VM(3), matières VM(5), sous-traitance VM(6), machine VM(7), main d'œuvre VM(8), ateliers VM(9…18), poids acheté RM(4)
public sealed record EntreesMillePlus(decimal Port, decimal Papier, decimal PapierFraisGeneraux, decimal Matieres,
    decimal SousTraitance, decimal Machine, decimal MainOeuvre, decimal Ateliers, decimal PoidsAchete);

// Lot S5d : pied mille plus (SPRECA, méthodes A et F) : VM(40) PRA, VM(30) frais généraux (manutention, sans frais
// administratifs), VM(43) majorations, VM(44) frais commerciaux (sans honoraires), VM(31) prix de revient, VM(32) / VM(33)
// PV mini / conseillé, VM(35) / VM(36) les mêmes ramenés à l'unité de vente (PUINI : ÷ 1000 / diviseur)
public sealed record PiedMillePlus(decimal Pra, decimal FraisGeneraux, decimal Majorations, decimal FraisCommerciaux,
    decimal PrixRevient, decimal PvMini, decimal PvConseille, decimal PvMiniUv, decimal PvConseilleUv,
    // Lot S5j : détail écrit dans D5000F (DEMESM, DEMRIM, DEMFFM, DEMFSM, DEMCRM, DEMFMM)
    decimal Escompte = 0, decimal Ristourne = 0, decimal FraisFinanciers = 0, decimal FraisStockage = 0,
    decimal MajorationReglement = 0, decimal Manutention = 0);

// Pied du devis : V(40) PRA, V(30) frais généraux (avec manutention et frais administratifs), V(43) majorations,
// V(44) frais commerciaux, V(31) prix de revient, V(32) / V(33) PV mini / conseillé (et par unité de vente)
public sealed record ResultatPied(decimal Pra, decimal FraisGeneraux, decimal FraisManutention, decimal FraisAdministratifs,
    decimal Escompte, decimal Ristourne, decimal FraisFinanciers, decimal FraisStockage, decimal MajorationReglement,
    decimal Majorations, decimal FraisCommerciaux, decimal PrixRevient, decimal PvMini, decimal PvConseille,
    decimal PvMiniUv, decimal PvConseilleUv, bool MethodePortee, PiedMillePlus? MillePlus = null,
    DetailMethodePied? Detail = null);           // lot S5f : méthodes B et C

public sealed record PapierElement(decimal PoidsAvecGache, decimal PoidsSansGache, decimal PoidsAchete,
    decimal ValeurUtilisee, decimal ValeurAchetee, bool Compte, string Provenance,
    decimal PoidsMillePlus = 0, decimal ValeurMillePlus = 0);     // lot S5d : RM(1) = RM(3) et VM(2) de SPPIED

public static class CalculDev100
{
    // Majoration selon le nombre de jours d'échéance (DEV100, SELECT sur CNBJOU) : 120 jours ou plus → TFM(10), 90 → TFM(9),
    // 60 ou 45 → TFM(8), 30 le 31 ou le 15 → TFM(8) ; sinon aucune
    public static decimal MajorationReglement(int jours, int jourLe, decimal majoration60, decimal majoration90, decimal majoration120) =>
        jours switch
        {
            >= 120 => majoration120,
            90 => majoration90,
            60 or 45 => majoration60,
            30 when jourLe is 31 or 15 => majoration60,
            _ => 0,
        };

    // ---------- outils de précision RPG ----------
    private static readonly decimal[] Puissances =
        [1m, 10m, 100m, 1000m, 10000m, 100000m, 1000000m, 10000000m, 100000000m, 1000000000m, 10000000000m, 100000000000m];

    internal static decimal T(decimal v, int d) => Math.Truncate(v * Puissances[d]) / Puissances[d];
    internal static decimal H(decimal v, int d) => Math.Round(v, d, MidpointRounding.AwayFromZero);
    private static decimal Div(decimal a, decimal b) => b == 0 ? 0 : a / b;

    // Hauteur d'un devis en pouces (114 = 11 pouces 4/6) convertie en millimètres (poucetomm)
    private static decimal Mm(decimal zone) => PoucesDevis.PouceVersMm(PoucesDevis.Hau(zone));

    // V(3) de DEV100 : papier compté dans la base des frais généraux, sauf papier de stock (S) et papier fourni par le client
    // (C) quand le type de produit l'exclut (TPFGPA = 'N')
    public static bool BaseFraisGenerauxPapier(string? provenance, TypeProduit? tp) =>
        provenance switch { "S" => false, "C" => tp?.FraisGenerauxPapierClient ?? true, _ => true };

    // ---------- CALNTR ----------
    public static QuantitesElement Calntr(ElementDevis e, Func<string, int, string, PliImposition?>? plis = null)
    {
        var d = e.devis;
        var tp = d?.typeProduit;
        var q = new QuantitesElement { SansPapier = e.SansPapier, Ntrg = e.ToursGacheFixe };
        var pouces = PoucesDevis.EstPouces(d?.CodeHauteur);
        decimal pli = d?.NbPli ?? 0;
        if (pli == 0 || (d?.TypePli ?? "").Trim() != "E") pli = 1;
        decimal qted = d?.Quantite ?? 0;
        decimal qtee = e.Quantite;
        decimal w4ntr = T(Div(qtee != 0 ? qtee : qted, pli), 0);
        decimal w4qte = qtee != 0 ? qtee : qted;

        decimal ntrm = T(Div(1000, pli), 0);
        ntrm = T(Div(T(ntrm * w4qte, 2), qted), 0);
        decimal w4qtem = ntrm;

        decimal z32 = T((tp?.PourcentageMacule ?? 0) / 100m, 2) + 1;
        decimal gram = e.support?.grammage ?? 0;

        // Format fini (celui du devis si l'élément n'en a pas)
        decimal lrff = e.formatFini?.Largeur ?? 0, haff = e.formatFini?.Hauteur ?? 0;
        if (haff == 0 && lrff == 0) { lrff = d?.formatFini?.Largeur ?? 0; haff = d?.formatFini?.Hauteur ?? 0; }
        var suff = T(T(lrff * (pouces ? Mm(haff) : haff), 6) / 1000000, 6);
        q.Pdff = T(T(T(suff * gram, 6) / 1000, 6) * z32, 6);

        // Format développé (ouvert), avec les fonds perdus
        decimal lrfo = e.formatOuvert?.Largeur ?? 0, hafo = e.formatOuvert?.Hauteur ?? 0;
        if (lrfo == 0 && hafo == 0 && Precalculs.EstPlat(d))
        {
            // SPFMOU (lot S3c-9) : W4HAFF = hauteur finie en mm
            var fo = FormatOuvertPli.Calculer(lrff, pouces ? Mm(haff) : haff, e.TypePli ?? "", e.Pages, e.TailleFondPerdu,
                e.Depassant ?? "", e.TailleDepassant, plis);
            lrfo = fo.Largeur; hafo = fo.Hauteur;
            q.FormatOuvertNonCalcule = lrfo == 0 || hafo == 0;
        }
        if (e.FondPerdu?.Trim() == "O") { lrfo += 2 * e.TailleFondPerdu; hafo += 2 * e.TailleFondPerdu; }
        q.Sufo = T(T(lrfo * (pouces ? Mm(hafo) : hafo), 6) / 1000000, 6);
        q.Pdfo = T(T(T(q.Sufo * gram, 6) / 1000, 6) * z32, 6);

        // Format de tirage
        decimal lrft = e.formatTirage?.Largeur ?? 0;
        decimal haum = pouces ? Mm(e.formatTirage?.Hauteur ?? 0) : T(e.formatTirage?.Hauteur ?? 0, 0);
        q.Suft = T(T(lrft * haum, 6) / 1000000, 6);
        q.Pdft = T(T(T(q.Suft * gram, 6) / 1000, 6) * z32, 6);
        decimal nml = haum;

        // Format papier (hauteur de tirage si non saisie), divisé par le nombre de feuilles en cas de refente
        decimal lrfp = e.support?.Format?.Largeur ?? 0, hafp = e.support?.Format?.Hauteur ?? 0;
        if (hafp == 0) hafp = e.formatTirage?.Hauteur ?? 0;
        q.Sufp = T(T(lrfp * (pouces ? Mm(hafp) : hafp), 6) / 1000000, 6);
        if (e.NbFeuilles != 0) q.Sufp = T(q.Sufp / e.NbFeuilles, 6);
        q.Pdfp = T(T(T(q.Sufp * gram, 9) / 1000, 9) * z32, 9);

        // Tours : quantité × éléments identiques / poses, arrondi au-dessus ; gâche variable TRONQUÉE
        decimal idem = e.ElementsIdentiques;
        var z154 = T(idem * w4ntr, 4);
        if (e.Poses > 0)
        {
            z154 = T(z154 / e.Poses, 4);
            q.Ntrh = T(z154, 0);
            if (q.Ntrh < z154) q.Ntrh += 1;
        }
        else q.Ntrh = T(z154, 0);
        decimal gache = e.GacheVariable != 0 ? e.GacheVariable : d?.GacheVariable ?? 0;
        var gacpro = T(T(q.Ntrh * gache, 0) / 100, 0);
        q.Ntr = q.Ntrh + gacpro;

        // Métrage linéaire avec et sans gâche
        q.Nmla = T(T(nml * q.Ntr, 4) / 1000, 0);
        q.Nml = T(T(nml * q.Ntrh, 4) / 1000, 0);

        // Tours mille plus
        z154 = tp?.GacheMillePlus == true ? T(gache / 100, 4) + 1 : 1;
        z154 = T(T(z154 * idem, 4) * ntrm, 4);
        if (e.Poses > 0)
        {
            q.Ntrm = T(z154 / e.Poses, 0);
            if (q.Ntrm == 0) q.Ntrm = 1;
        }
        else q.Ntrm = T(z154, 0);

        // Surfaces et poids totaux
        q.Stfo = T(T(q.Sufo * w4qte, 6) * idem, 6);
        q.Smfo = T(T(q.Sufo * w4qtem, 6) * idem, 6);
        q.Ptfo = T(T(q.Pdfo * w4qte, 6) * idem, 6);
        q.Pmfo = T(T(q.Pdfo * w4qtem, 6) * idem, 6);
        q.Stft = T(q.Suft * q.Ntrh, 6);
        q.Smft = T(q.Suft * q.Ntrm, 6);
        q.Ptft = T(q.Pdft * q.Ntrh, 6);
        q.Pmft = T(q.Pdft * q.Ntrm, 6);
        q.Stfp = T(q.Sufp * q.Ntrh, 6);
        q.Smfp = T(q.Sufp * q.Ntrm, 6);
        q.Ptfp = T(q.Pdfp * q.Ntrh, 6);
        q.Pmfp = T(q.Pdfp * q.Ntrm, 6);

        // Poids papier de l'élément = (tours + gâche fixe) × poids de la feuille (calculé même sans papier : seul le
        // cumul E9 l'exclut)
        q.Pdsp = T((q.Ntr + q.Ntrg) * q.Pdfp, 3);
        return q;
    }

    // ---------- Cumul E9 : totaux du devis (les poids et surfaces des éléments sans papier ne sont pas cumulés) ----------
    public static QuantitesElement Agregat(IEnumerable<QuantitesElement> elements)
    {
        var t = new QuantitesElement();
        foreach (var q in elements)
        {
            t.Ntr += q.Ntr; t.Ntrm += q.Ntrm; t.Nml += q.Nml;
            if (q.SansPapier) continue;
            t.Pdsp += q.Pdsp; t.Pdff += q.Pdff;
            t.Sufo += q.Sufo; t.Pdfo += q.Pdfo; t.Suft += q.Suft; t.Pdft += q.Pdft; t.Sufp += q.Sufp; t.Pdfp += q.Pdfp;
            t.Stfo += q.Stfo; t.Ptfo += q.Ptfo; t.Stft += q.Stft; t.Ptft += q.Ptft; t.Stfp += q.Stfp; t.Ptfp += q.Ptfp;
            t.Smfo += q.Smfo; t.Pmfo += q.Pmfo; t.Smft += q.Smft; t.Pmft += q.Pmft; t.Smfp += q.Smfp; t.Pmfp += q.Pmfp;
        }
        return t;
    }

    // ---------- SPPROP : base de calcul ----------
    // horsGache : « O » = la ligne ne supporte pas la gâche (section, matière ou fournisseur), « N » = avec gâche
    public static (decimal Base, decimal BaseMp) Spprop(LigneFabrication l, ElementDevis e, QuantitesElement q, QuantitesElement e9,
        string typeLigne, string horsGache, string typeFrais, bool ajoutGacheFixe)
    {
        var d = e.devis;
        var r = l.regle;
        int i = e.Id;
        bool tpgaca = d?.typeProduit?.CalculGacheAutomatique == true;
        decimal pgav = l.GacheProgressive, perv = l.GacheEtape, perf = l.GacheFixeApresEtape;
        decimal qted = d?.Quantite ?? 0, qtee = e.Quantite, txga = d?.GacheVariable ?? 0;
        decimal haft = e.formatTirage?.Hauteur ?? 0;
        bool avecGache = horsGache == "N";
        decimal b, bm;

        switch (r.typeBase)
        {
            case TypeBase.Exemplaires:
                bm = 1000;
                if (qtee != 0) { b = qtee; bm = T(Div(bm * qtee, qted), 3); }
                else b = qted;
                if (avecGache)
                {
                    if (tpgaca && i < 31 && pgav > 0) { b = T(b * pgav / 100 + perf, 3); bm = T(bm * pgav / 100, 3); }
                    else if (txga > 0)
                    {
                        var z = T((100 + txga) / 100, 6);
                        b = T(z * b, 3); bm = T(z * bm, 3);
                    }
                }
                break;

            case TypeBase.MetrageElement:
                if (tpgaca && pgav > 0)
                {
                    b = T(q.Nml * pgav / (100 + perv) + perf * (haft / 1000), 3);
                    bm = T(Div(b * q.Ntrm, q.Ntrh), 3);
                }
                else { b = q.Nml; bm = T(Div(T(q.Nml * q.Ntrm, 8), q.Ntrh), 3); }
                if (avecGache)
                {
                    if (tpgaca) { b = T(q.Nml * pgav / 100 + perf * (haft / 1000), 3); bm = T(bm * pgav / 100, 3); }
                    else { b = q.Nmla; bm = T(Div(q.Nmla * q.Ntrm, q.Ntr), 3); }
                }
                break;

            case TypeBase.ToursElement:
                if (tpgaca && pgav > 0) { b = T(q.Ntrh * pgav / (100 + perv) + perf, 3); bm = q.Ntrm; }
                else { b = q.Ntrh; bm = q.Ntrm; }
                if (avecGache)
                {
                    if (tpgaca && pgav > 0) { b = T(q.Ntrh * pgav / 100 + perf, 3); bm = T(q.Ntrm * pgav / 100, 3); }
                    else { b = q.Ntr; bm = q.Ntrm; }
                }
                if (typeLigne == "O" && ajoutGacheFixe) b += q.Ntrg;
                break;

            case TypeBase.ToursTotal:
                b = e9.Ntr; bm = e9.Ntrm;
                break;

            case TypeBase.MetrageEntete:
                decimal haum = PoucesDevis.EstPouces(d?.CodeHauteur) ? Mm(d?.formatFini?.Hauteur ?? 0) : d?.formatFini?.Hauteur ?? 0;
                b = T(T(qted / 1000, 3) * haum, 3);
                bm = haum;
                if (txga > 0 && avecGache)
                {
                    var z = T((100 + txga) / 100, 6);
                    b = T(z * b, 3); bm = T(z * bm, 3);
                }
                break;

            case TypeBase.Feuilles:
                b = horsGache == "O" ? q.Ntr : q.Ntr + q.Ntrg;
                bm = q.Ntrm;
                if (e.NbFeuilles > 0) { b = T(b / e.NbFeuilles, 3); bm = T(q.Ntrm / e.NbFeuilles, 3); }
                break;

            case TypeBase.UC:
                decimal embp = d?.EmballagePar ?? 0;
                if (embp > 0) { b = T(qted / embp, 3); bm = T(1000 / embp, 3); }
                else { b = 0; bm = 0; }
                break;

            default:
                b = 1; bm = 0;
                break;
        }

        // Proportion au nombre d'éléments identiques
        if ((e.FraisFixesMultiplies ?? "") != "N" && r.ProportionnelElementsIdentiques
            && (typeLigne != "O" || typeFrais == "F" || (typeFrais == "P" && r.typeBase == TypeBase.Exemplaires)))
        {
            b = T(b * e.ElementsIdentiques, 3);
            bm = T(bm * e.ElementsIdentiques, 3);
        }

        // Proportion surface ou poids
        bool surface = r.typeBaseSurface != TypeBaseSurfacePoids.Aucune;
        var fmt = surface ? (int)r.typeBaseSurface : (int)r.typeBasePoids;
        if (fmt > 0)
        {
            if (fmt > 3 && bm <= 0) bm = 1;
            var src = i < 31 ? q : e9;
            (decimal fb, decimal fm) = (fmt, surface) switch
            {
                (1, true) => (src.Sufo, src.Sufo), (2, true) => (src.Suft, src.Suft), (3, true) => (src.Sufp, src.Sufp),
                (4, true) => (src.Stfo, src.Smfo), (5, true) => (src.Stft, src.Smft), (6, true) => (src.Stfp, src.Smfp),
                (1, false) => (src.Pdfo, src.Pdfo), (2, false) => (src.Pdft, src.Pdft), (3, false) => (src.Pdfp, src.Pdfp),
                (4, false) => (src.Ptfo, src.Pmfo), (5, false) => (src.Ptft, src.Pmft), (6, false) => (src.Ptfp, src.Pmfp),
                _ => (1m, 1m),
            };
            b = T(b * fb, 3);
            bm = T(bm * fm, 3);
            if (avecGache && fmt > 3 && i < 31)
            {
                if (tpgaca) { if (pgav > 0) b = T(b * pgav / 100 + perf, 3); }
                else if (q.Ntrh > 0) b = T(b / q.Ntrh * q.Ntr, 3);
            }
        }
        return (b, bm);
    }

    // ---------- Valeur du papier d'un élément (SPPIED l. 9195, SPUACH l. 9837, conversion STO141B) ----------
    // null si l'élément n'a pas de papier codé (DDPAPI = 0, sorte « * ») ou est un pseudo-élément.
    public static PapierElement? Papier(ElementDevis e, QuantitesElement q, decimal perteBobine)
    {
        if (e.Id >= 31 || e.CodePapier == 0 || e.SansPapier) return null;
        var s = e.support;
        decimal con = s?.ConditionnePar ?? 0;
        decimal haft = e.formatTirage?.Hauteur ?? 0;
        var foub = (e.FeuilleOuBobine ?? "").Trim();

        // Poids sans gâche (R2) et avec gâche (R1)
        var r2 = T(q.Ntr * q.Pdfp, 3);
        var r1 = q.Ntr > 0 ? T(r2 * (T(q.Ntrg / q.Ntr, 6) + 1), 3) : r2;

        // Poids acheté (R3) : unités de conditionnement entières en feuilles, bobines entières en bobine
        decimal r3;
        decimal tourx = q.Ntrg + q.Ntr;
        if (foub == "F")
        {
            decimal nbft = e.NbFeuilles == 0 ? 1 : e.NbFeuilles;
            if (con == 0) con = 1;
            var trfe = H(tourx / nbft, 0);
            if (trfe == 0) trfe = 1;
            var koefau = T(trfe / con, 6);
            var nbUnit = Math.Truncate(trfe / con);
            var nbUnitAchetees = trfe - nbUnit * con != 0 ? nbUnit + 1 : nbUnit;
            koefau = koefau == 0 ? 0 : T(nbUnitAchetees / koefau, 6);
            r3 = T(r1 * koefau, 3);
        }
        else if (con > perteBobine && haft > 0 && con > 1)
        {
            var mlBob = T(con - perteBobine, 2);
            var toursDansBobine = T(T(mlBob / (haft / 1000), 6), 0);
            var metrage = T(T(tourx * haft, 6) / 1000, 6);
            var nbBob = toursDansBobine > 0 ? Math.Truncate(tourx / toursDansBobine) : 0;
            var reste = toursDansBobine > 0 ? tourx - nbBob * toursDansBobine : 0;
            var ratio = metrage > 0 ? T((nbBob * con + reste * haft / 1000) / metrage, 6) : 0;
            r3 = T(q.Pdfp * tourx * ratio, 3);
        }
        else r3 = T(T(q.Pdfp * tourx, 6), 3);

        // Prix d'achat (DDPA dans l'unité DDUA) ramené au poids acheté
        decimal pa = s?.PrixAchat ?? 0;
        var unite = (s?.UniteAchat ?? "").Trim();
        decimal montant;
        if (unite == "KG") montant = T(r3 * pa, 6);
        else
        {
            var quantite = ConvertirDepuisKg(T(r3, 3), unite, foub, s?.Format?.Largeur ?? 0, s?.Format?.Hauteur ?? 0, s?.grammage ?? 0);
            montant = T((quantite ?? 0) * pa, 6);
        }
        decimal v1 = 0, v2 = 0, vm = 0;
        // Lot S5d : mille plus : RM(1) = E4NTRM × E4PDFP, sans gâche ni unité d'achat (RM(3) = RM(1)), VM(2) = RM(3) × prix au kg
        var rm1 = T(T(q.Ntrm * q.Pdfp, 6), 3);
        if (r3 > 0)
        {
            var prixKg = T(montant / r3, 9);
            v1 = T(prixKg * r1, 2);
            v2 = T(prixKg * r3, 2);
            vm = T(prixKg * rm1, 2);
        }
        var provenance = (s?.Provenance ?? "").Trim();
        bool compte = provenance != "C";
        // Papier stocké : poids et valeur achetés = utilisés (DDHSTK = O, DEV100 l. 9299) ; recette du 23/11 (Dennis) : aussi
        // pour un papier pris en stock (provenance « S »), écart volontaire avec DEV100
        if (compte && ((e.PapierStocke ?? "") == "O" || provenance == "S") && foub == "F") { v2 = v1; r3 = r1; }

        // Recette du 20/11 (Dennis, Julien) : la valeur du papier achetée (V(4)) et mille plus (VM(2)) sont celles de
        // DEV100P2 (édition), qui fait foi : DEV100 arrondissait au supérieur le nombre de feuilles et le prix (38,87 au
        // lieu de 39,44 sur le devis 07427). ÉCART VOLONTAIRE avec DEV100 : le PRA peut différer de celui qu'il a enregistré.
        var d = e.devis;
        var tp = d?.typeProduit;
        var p2 = PapierDev100P2.Calculer(new PapierDev100P2.Entree(s?.Format?.Largeur ?? 0, s?.Format?.Hauteur ?? 0, haft,
            e.NbFeuilles, s?.grammage ?? 0, q.Ntr, q.Ntrg, e.GacheVariable != 0 ? e.GacheVariable : d?.GacheVariable ?? 0, q.Ntrm,
            q.Nml, foub, s?.ConditionnePar ?? 0, (e.PapierStocke ?? "").Trim(), e.CodePapier, (e.Sorte ?? "").Trim(), provenance,
            unite, pa, PoucesDevis.EstPouces(d?.CodeHauteur), tp?.PourcentageMacule ?? 0, tp?.GacheMillePlus == true, perteBobine));
        v2 = p2.Valeur;
        vm = p2.ValeurMillePlus;
        return new PapierElement(r1, r2, r3, v1, v2, compte, provenance, rm1, vm);
    }

    // Conversion d'une quantité en kilos vers l'unité d'achat (port de STO141B, conversions depuis KG uniquement).
    // null : conversion non prévue par STO141B (le RPG laisse alors la quantité à 0).
    public static decimal? ConvertirDepuisKg(decimal kg, string unite, string foub, decimal largeur, decimal hauteur, decimal grammage)
    {
        if (unite == "KG") return kg;
        var fb = foub is "F" or "B" ? foub : hauteur == 0 ? "B" : "F";
        if (!ConversionsKg.Contains(unite + fb)) return null;
        decimal surfM2 = H(T(hauteur / 1000, 4) * T(largeur / 1000, 4), 8);
        decimal poidKg = H(T(surfM2 * grammage, 8) / 1000, 8);
        decimal NbFeuilles() => poidKg == 0 ? 0 : H(kg / poidKg, 0);
        switch (unite)
        {
            case "M2": return fb == "F" ? H(NbFeuilles() * surfM2, 9) : grammage == 0 ? 0 : H(T(kg * 1000, 8) / grammage, 9);
            case "UN": return poidKg == 0 ? 0 : H(kg / poidKg, 4);
            case "ML":
                var surface = grammage == 0 ? 0 : H(T(kg * 1000, 8) / grammage, 8);
                var largM = T(largeur / 1000, 4);
                return largM == 0 ? 0 : H(surface / largM, 9);
            case "CM": return fb == "F" ? H(T(NbFeuilles() * surfM2, 9) / 100, 9) : grammage == 0 ? 0 : H(H(T(kg * 1000, 8) / grammage, 8) / 100, 9);
            case "CK": return H(kg / 100, 9);
            case "TO": return H(kg / 1000, 9);
            case "RA": return T(NbFeuilles() / 500, 9);
            case "LM": return T(NbFeuilles() / 1000, 9);
            default: return null;
        }
    }

    // Conversions depuis KG autorisées par STO141B (table TOPT : unité cible + F feuille / B bobine)
    private static readonly HashSet<string> ConversionsKg =
        ["KGF", "KGB", "M2F", "M2B", "UNF", "MLB", "CMF", "CMB", "CKF", "CKB", "RAF", "LMF", "TOF", "TOB"];

    // ---------- Pied du devis (SPPIED l. 9930, SPRECA l. 9861, CALTOX l. 10478, REC200 / REC250, PUINI) ----------
    // Méthodes A et F ; B et C depuis le lot S5f (p.Methodes requis). Autres méthodes : MethodePortee = false.
    public static ResultatPied Pied(EntreesPied p)
    {
        var t = p.Taux;
        decimal pra = p.Port + p.Papier + p.Matieres + p.SousTraitance + p.Ateliers;
        var bc = p.Methodes;
        if (!(p.Methode is "A" or "F" || p.Methode is "B" or "C" && bc is not null))
            return new ResultatPied(pra, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, false);
        if (p.Methode == "B") return PiedMethodeB(p, bc!, pra);

        // Frais généraux par poste, manutention et frais administratifs
        decimal Fg(decimal v, decimal taux) => T(T(v * taux, 6) / 100, 2);
        // TFM(1) de la société : la mesure du 02/11 montre que DETFG n'est pas le taux appliqué (0 dans D5000F, FG papier = 10 %)
        var fgPapier = Fg(p.PapierFraisGeneraux, p.Tfm[0]);
        var fgMo = Fg(p.MainOeuvre, p.Tfm[1]);
        var fgMachine = Fg(p.Machine, p.Tfm[2]);
        var fgSt = Fg(p.SousTraitance, p.Tfm[3]);
        var fgMatiere = Fg(p.Matieres, p.Tfm[4]);
        var manutention = T(p.PoidsAchete * t.Manutention, 2);
        var administratifs = t.FraisAdministratifs;
        var fraisGeneraux = manutention + fgPapier + fgSt + fgMatiere + fgMo + fgMachine + administratifs;   // V(30) = TPRAP2
        var praFrais = pra + fraisGeneraux;                                                                    // TPRAPG

        // Lot S5f, méthode C (REC250) : marges mini / conseillée et commission par tranche de PRA (F500F) ;
        // A et F : marges TFM(6) / TFM(7), commission de l'en-tête (W5TCO)
        decimal commission = t.Commission, margeMini = T(p.Tfm[5] / 100, 4), margeConseillee = T(p.Tfm[6] / 100, 4);
        if (p.Methode == "C")
        {
            var tr = bc!.Tranches ?? new TranchesMethodeC([], [], [], [], []);
            var x = MethodesPied.Rang(Math.Truncate(praFrais) % 10_000_000m, tr.Valeurs, tr.MargesMini);   // ABCIS1 7,0
            margeMini = T(MethodesPied.Valeur(tr.MargesMini, x), 2);                                          // TMN1 4,2
            margeConseillee = T(MethodesPied.Valeur(tr.MargesConseillees, x), 2);                             // TCN1 4,2
            var x2 = MethodesPied.Rang(margeConseillee, tr.Marges, tr.Commissions);
            commission = T(T(bc.CoefficientRepresentant * MethodesPied.Valeur(tr.Commissions, x2), 4) * 100, 2);   // F5TCO
        }

        // CALTOX : taux des frais commerciaux, des majorations, total, et taux du PV conseillé
        var tauxCommerciaux = T(t.TauxHonoraires + commission, 4);
        var tauxMajorations = t.Escompte + t.FraisFinanciers + t.MajorationReglement + t.FraisStockage + t.Ristourne;
        var tauxTotal = T((tauxMajorations + tauxCommerciaux) / 100, 4);
        // Marges : TFM(6) / TFM(7) de la société (DETMGM / DETMGC ne sont jamais alimentés par DEV100)
        var tauxPvc = T(1 / T(margeConseillee + 1, 4), 4) - tauxTotal;
        var pvConseille = tauxPvc == 0 ? 0 : T(T(praFrais + t.MontantHonoraires, 6) / tauxPvc, 2);           // V(33) = V(38)

        // Majorations et frais commerciaux sur le PV conseillé
        decimal Maj(decimal taux) => T(T(taux * pvConseille, 4) / 100, 2);
        var escompte = Maj(t.Escompte);
        var fraisFinanciers = Maj(t.FraisFinanciers);
        var ristourne = Maj(t.Ristourne);
        var majorationReglement = Maj(t.MajorationReglement);
        var fraisStockage = Maj(t.FraisStockage);
        var majorations = escompte + ristourne + fraisFinanciers + fraisStockage + majorationReglement;      // V(43)
        var commerciaux = Maj(tauxCommerciaux) + (t.TauxHonoraires == 0 ? t.MontantHonoraires : 0);          // V(44)

        var prixRevient = pra + fraisGeneraux + majorations + commerciaux;                                     // V(31)
        var tauxPvm = T(1 / T(margeMini + 1, 4), 4);
        var pvMini = tauxPvm == 0 ? 0 : T(prixRevient / tauxPvm, 2);                                          // V(32)

        // Lot S5d : mille plus (VM) ; lot S5j : écrit dans D5000F (colonnes …M)
        PiedMillePlus? millePlus = null;
        if (p.MillePlus is { } m)
        {
            // FG mille plus : MULT dans une zone 10,2 puis DIV 100 (pas de zone intermédiaire à 6 décimales)
            decimal FgM(decimal v, decimal taux) => T(T(v * taux, 2) / 100, 2);
            var manutentionM = T(m.PoidsAchete * t.Manutention, 2);                                                           // F5MFMM
            var fraisGenerauxM = manutentionM + FgM(m.PapierFraisGeneraux, p.Tfm[0])
                + FgM(m.SousTraitance, p.Tfm[3]) + FgM(m.Matieres, p.Tfm[4]) + FgM(m.MainOeuvre, p.Tfm[1]) + FgM(m.Machine, p.Tfm[2]);  // TPRAM2 = VM(30)
            var praM = m.Port + m.Papier + m.Matieres + m.SousTraitance + m.Ateliers;                                            // VM(40)
            var pvConseilleM = tauxPvc == 0 ? 0 : T((praM + fraisGenerauxM) / tauxPvc, 2);                                       // VM(33) = VM(38)
            decimal MajM(decimal taux) => T(T(taux * pvConseilleM, 4) / 100, 2);
            var majorationsM = MajM(t.Escompte) + MajM(t.Ristourne) + MajM(t.FraisFinanciers) + MajM(t.FraisStockage)
                + MajM(t.MajorationReglement);                                                                                  // VM(43)
            var commerciauxM = MajM(tauxCommerciaux);                                                                           // VM(44)
            var prixRevientM = praM + fraisGenerauxM + majorationsM + commerciauxM;                                             // VM(31)
            var pvMiniM = tauxPvm == 0 ? 0 : T(prixRevientM / tauxPvm, 2);                                                      // VM(32)
            millePlus = new PiedMillePlus(praM, fraisGenerauxM, majorationsM, commerciauxM, prixRevientM, pvMiniM, pvConseilleM,
                MillePlusParUniteVente(pvMiniM, p.DiviseurUniteVente), MillePlusParUniteVente(pvConseilleM, p.DiviseurUniteVente),
                MajM(t.Escompte), MajM(t.Ristourne), MajM(t.FraisFinanciers), MajM(t.FraisStockage), MajM(t.MajorationReglement), manutentionM);
        }

        return new ResultatPied(pra, fraisGeneraux, manutention, administratifs, escompte, ristourne, fraisFinanciers,
            fraisStockage, majorationReglement, majorations, commerciaux, prixRevient, pvMini, pvConseille,
            ParUniteVente(pvMini, p.Quantite, p.DiviseurUniteVente), ParUniteVente(pvConseille, p.Quantite, p.DiviseurUniteVente), true,
            millePlus, p.Methode == "C" ? new DetailMethodePied(commission, pvConseille, 0, 0, 0, 0) : null);
    }

    // ---------- Lot S5f : pied méthode B (SPRECA l. 10055–10345, récap DEV10015) ----------
    // PV « en dehors » V(38) : PV remis ramené à la quantité s'il est saisi, sinon PV conseillé calculé sans commission ;
    // frais généraux = TFM(1) % de V(38) ; majorations sur V(38) + manutention + frais administratifs + majoration quantité
    // juste ; commission de la table ratio PV / base (TRP / TCM) × ICOEF. ÉCART : la majoration quantité juste mille plus
    // (F5CMAJM) est prise nulle (le RPG la calcule sur un TPRAMG pas encore alimenté, reste du calcul précédent).
    private static ResultatPied PiedMethodeB(EntreesPied p, EntreesMethodesPied bc, decimal pra)
    {
        var t = p.Taux;
        var m = p.MillePlus;
        var forfait = p.DiviseurUniteVente is 999999999m or 0m;
        var manutention = T(p.PoidsAchete * t.Manutention, 2);                           // F5MFMA
        var manutentionM = m is null ? 0 : T(m.PoidsAchete * t.Manutention, 2);          // F5MFMM
        var administratifs = t.FraisAdministratifs;                                       // F5MFA
        var tprap2 = manutention + administratifs;                                        // TPRAP2
        var praM = m is null ? 0 : m.Port + m.Papier + m.Matieres + m.SousTraitance + m.Ateliers;   // VM(40)

        // TPRAPG : sous-total PRA (+ majoration quantité juste) + TPRAP2 ; TPRAMG : VM(29), VM(4) à VM(8) + TPRAM2
        var tprapg = pra;
        decimal majorationQj = 0;
        if (bc.QuantiteJuste)
        {
            majorationQj = T(bc.CoefficientQuantiteJuste * tprapg / 100, 2);              // F5CMAJ
            tprapg += majorationQj;
        }
        tprapg += tprap2;
        var tpramg = m is null ? 0 : m.Port + m.Papier + m.Matieres + m.SousTraitance + m.Machine + m.MainOeuvre + manutentionM;

        // Frais de stockage 2e formule (E2OPT2 = 'O') : TPRAPG × E2MOIS / 100 × CMFS(E2FATL)
        decimal stockage2 = 0, stockage2M = 0;
        if (bc.StockageDeuxiemeFormule)
        {
            decimal Cmfs(int i) => i < bc.CoefficientsStockage.Length ? bc.CoefficientsStockage[i] : 0;
            decimal? coef = bc.Facturation.Trim() switch { "1" => Cmfs(0), "2" => Cmfs(1), "3" => Cmfs(2), _ => null };
            if (coef is { } c)
            {
                stockage2 = T(T(tprapg * bc.EspacementMois / 100, 4) * c, 2);
                stockage2M = T(T(tpramg * bc.EspacementMois / 100, 4) * c, 2);
            }
            tprapg += stockage2;
            tpramg += stockage2M;
        }

        // CALTOX sans commission (W5TCO = 0) : PV mini (sauf prix de cession) et PV conseillé
        var tauxMajorations = t.Escompte + t.FraisFinanciers + t.MajorationReglement + t.FraisStockage + t.Ristourne;
        var tauxTotal = T((tauxMajorations + T(t.TauxHonoraires, 4)) / 100, 4);
        var tauxPvm = T(1 / T(p.Tfm[5] / 100 + 1, 4), 4) - tauxTotal;
        var tauxPvc = T(1 / T(p.Tfm[6] / 100 + 1, 4), 4) - tauxTotal;
        var baseHonoraires = T(tprapg + t.MontantHonoraires, 6);
        decimal pvMini = 0, pvMiniM = 0, pvConseille = 0, pvConseilleM = 0;
        if (!bc.PrixCession && tauxPvm != 0)
        {
            pvMini = T(baseHonoraires / tauxPvm, 2);                                      // V(32)
            pvMiniM = T(tpramg / tauxPvm, 2);
        }
        if (tauxPvc != 0)
        {
            pvConseille = T(baseHonoraires / tauxPvc, 2);                                 // V(33)
            pvConseilleM = T(tpramg / tauxPvc, 2);
        }

        // V(38) / VM(38) : PV remis (par unité de vente) ramené à la quantité, sinon PV conseillé
        var v38 = bc.PvRemisUv == 0 ? pvConseille
            : forfait ? bc.PvRemisUv : T(T(bc.PvRemisUv / p.DiviseurUniteVente, 6) * p.Quantite, 2);
        var vm38 = bc.PvRemisMillePlus == 0 ? pvConseilleM
            : forfait ? bc.PvRemisMillePlus : T(bc.PvRemisMillePlus * T(1000 / p.DiviseurUniteVente, 6), 2);

        // Commission : ratio V(38) / (TPRAPG + V(38) × taux total), arrondi au centime, dans la table TRP / TCM
        var baseCommission = T(tprapg + T(v38 * tauxTotal, 6), 2);
        var ratio = baseCommission == 0 ? 0 : H(v38 / baseCommission, 2);                // ZZ82
        var w5tco = T(MethodesPied.TauxTableCommission(ratio, bc.RatiosCommission, bc.TauxCommission) * bc.CoefficientRepresentant, 4);
        var commission = T(w5tco * 100, 2);                                                // F5TCO
        var tauxCommerciaux = T(t.TauxHonoraires + commission, 4);                         // TAUFCO

        // Récap (Z184 18,4 puis zone 2 décimales)
        decimal Pc(decimal taux, decimal v) => T(T(taux * v, 4) / 100, 2);
        var fraisGeneraux = Pc(p.Tfm[0], v38);                                            // V(30)
        var escompte = Pc(t.Escompte, v38);
        var fraisFinanciers = Pc(t.FraisFinanciers, v38);
        var ristourne = Pc(t.Ristourne, v38);
        var majorationReglement = Pc(t.MajorationReglement, v38);
        var fraisStockage = t.FraisStockage > 0 ? Pc(t.FraisStockage, v38) : stockage2;   // F5MFS
        var majorations = escompte + ristourne + fraisFinanciers + fraisStockage + majorationReglement + tprap2 + majorationQj;   // V(43)
        var commerciaux = Pc(tauxCommerciaux, v38) + (t.TauxHonoraires == 0 ? t.MontantHonoraires : 0);                      // V(44)
        var praTotal = pra + majorations;                                                 // V(45)
        var prixRevient = praTotal + commerciaux + fraisGeneraux;                         // V(31)

        PiedMillePlus? millePlus = null;
        decimal praTotalM = 0;
        if (m is not null)
        {
            var fraisStockageM = t.FraisStockage > 0 ? Pc(t.FraisStockage, vm38) : stockage2M;
            var majorationsM = Pc(t.Escompte, vm38) + Pc(t.Ristourne, vm38) + Pc(t.FraisFinanciers, vm38) + fraisStockageM
                + Pc(t.MajorationReglement, vm38) + manutentionM;                         // VM(43)
            var fraisGenerauxM = Pc(p.Tfm[0], vm38);
            var commerciauxM = Pc(tauxCommerciaux, vm38);
            praTotalM = praM + majorationsM;
            var prixRevientM = praTotalM + commerciauxM + fraisGenerauxM;
            millePlus = new PiedMillePlus(praM, fraisGenerauxM, majorationsM, commerciauxM, prixRevientM, pvMiniM, pvConseilleM,
                MillePlusParUniteVente(pvMiniM, p.DiviseurUniteVente), MillePlusParUniteVente(pvConseilleM, p.DiviseurUniteVente),
                Pc(t.Escompte, vm38), Pc(t.Ristourne, vm38), Pc(t.FraisFinanciers, vm38), fraisStockageM, Pc(t.MajorationReglement, vm38),
                manutentionM);
        }

        return new ResultatPied(pra, fraisGeneraux, manutention, administratifs, escompte, ristourne, fraisFinanciers,
            fraisStockage, majorationReglement, majorations, commerciaux, prixRevient, pvMini, pvConseille,
            ParUniteVente(pvMini, p.Quantite, p.DiviseurUniteVente), ParUniteVente(pvConseille, p.Quantite, p.DiviseurUniteVente), true,
            millePlus, new DetailMethodePied(commission, v38, majorationQj, stockage2, praTotal, praTotalM));
    }

    // PUINI, partie mille plus : VM(J) = VM(I) ÷ (1000 / diviseur), arrondi (DIV(H)) ; forfait : inchangé
    public static decimal MillePlusParUniteVente(decimal montant, decimal diviseur)
    {
        if (diviseur is 999999999m or 0m) return montant;
        var z = T(1000 / diviseur, 6);
        return z == 0 ? montant : H(montant / z, 2);
    }

    // PUINI : montant ramené à l'unité de vente (diviseur 999999999 = forfait, pas de conversion)
    public static decimal ParUniteVente(decimal montant, decimal quantite, decimal diviseur) =>
        diviseur is 999999999m or 0m || quantite == 0 ? montant : H(T(montant * diviseur, 4) / quantite, 2);

    // ---------- CALO / CALM / CALS ----------
    // tauxHoraire : taux machine + main d'œuvre retenus pour la valorisation (ceux enregistrés dans la ligne pour un recalcul à blanc)
    public static ResultatLigne Calculer(LigneFabrication l, ElementDevis e, QuantitesElement q, QuantitesElement e9, decimal tauxHoraire)
        => l switch
        {
            LigneFabricationOperation o => Calo(o, e, q, e9, tauxHoraire),
            LigneFabricationMatiere m => Calm(m, e, q, e9),
            LigneFabricationSousTraitance s => Cals(s, e, q, e9),
            _ => new ResultatLigne(0, 0, 0, 0, 0),
        };

    private static ResultatLigne Calo(LigneFabricationOperation l, ElementDevis e, QuantitesElement q, QuantitesElement e9, decimal tauxHoraire)
    {
        var r = l.regle;
        var op = l.operationMachine;
        decimal z = 1;
        if (r.UtilisationTemps)
        {
            if (l.TempsUnitaire == 0) l.TempsUnitaire = op.TempsStandard;
            z = T(z * l.TempsUnitaire, 9);
        }
        if (r.UtilisationNombre) z = T(z * l.Nombre, 9);
        if (r.UtilisationQuantite) z = T(z * l.Quantite, 9);
        if (r.UtilisationDiviseur && l.Diviseur > 0) z = T(z / l.Diviseur, 9);
        decimal cad = l.Cadence;
        if (r.UtilisationCadence)
        {
            if (cad == 0) cad = op.CadenceStandard;
            if (cad > 0) z = T(z / cad, 9);
        }

        var (b, bm) = Spprop(l, e, q, e9, "O", op.AvecGacheVariable ? "N" : "O", op.TypeFrais ?? "", op.AvecGacheFixe);

        // Abattement de la cadence sur la première heure (CCABAC)
        int abac = r.AbattementCadence;
        if (abac > 0 && abac != 100 && r.UtilisationCadence && cad > 0)
        {
            z = T(z * cad, 9);
            var resAvantCad = T(z * b, 9);
            var savCad = T(cad, 0);
            cad = T(cad * (abac / 100m), 0);
            if (resAvantCad > cad && savCad > 0)
            {
                var w = T(1 + (resAvantCad - cad) / savCad, 9);
                cad = T(resAvantCad / w, 0);
            }
            if (cad > 0) z = T(z / cad, 9);
        }

        var rsqt = T(b * z, 3);
        decimal rsm2;
        if (op.TypeFrais == OperationMachine.FraisProportionnel)
        {
            if (rsqt > 0 && rsqt < op.TempsMini) { rsqt = op.TempsMini; rsm2 = H(bm * z, 5); }
            else rsm2 = T(rsqt * T(Div(1000, e.devis?.Quantite ?? 0), 6), 5);
        }
        else rsm2 = 0;
        return new ResultatLigne(b, bm, rsqt, rsm2, T(rsqt * tauxHoraire, 2));
    }

    private static ResultatLigne Calm(LigneFabricationMatiere l, ElementDevis e, QuantitesElement q, QuantitesElement e9)
    {
        var r = l.regle;
        bool nonCodee = l.matiere is null;
        decimal kf = nonCodee ? 1 : l.Coefficient;
        // Matière supprimée : pas d'arrondi (DEV100 ne la lit pas et garde le GCAL de la matière lue avant, voir ReferentielDevisDb2)
        bool arrondi = !nonCodee && l.matiere!.ArrondiUnite && !l.matiere.Supprimee;
        string horsGache = nonCodee ? "O" : l.matiere!.AvecGacheVariable ? "N" : "O";

        decimal z = 1;
        if (r.UtilisationNombre) z = T(z * l.Nombre, 11);
        if (r.UtilisationQuantite) z = T(z * l.Quantite, 11);
        if (r.UtilisationCadence && l.Cadence > 0) z = T(z / l.Cadence, 11);
        if (r.UtilisationDiviseur && l.Diviseur > 0) z = T(z / l.Diviseur, 11);

        var (b, bm) = Spprop(l, e, q, e9, "M", horsGache, "", false);
        var rsqt = H(b * z, 3);
        var rsm2 = H(bm * z, 5);
        decimal coeff = b > 0 ? T(bm / b, 6) : 0;

        // Arrondi à l'unité supérieure (GCAL ≠ 'N')
        if (arrondi)
        {
            var fraction = rsqt - Math.Truncate(rsqt);
            if (fraction >= 0.001m)
            {
                rsqt = rsqt - fraction + 1;
                if (rsm2 > 0) rsm2 = T(coeff * rsqt, 5);
            }
        }
        var valeur = H(T(rsqt * kf, 6) * l.PrixAchat, 2);
        // Lot S5d : mille plus (SPPIED : TNRSM2 MULT(H) TNKF, puis MULT(H) TNPXFP, zone 9,2)
        var valeurMp = H(H(rsm2 * kf, 2) * l.PrixAchat, 2);
        return new ResultatLigne(b, bm, rsqt, rsm2, valeur, valeurMp);
    }

    private static ResultatLigne Cals(LigneFabricationSousTraitance l, ElementDevis e, QuantitesElement q, QuantitesElement e9)
    {
        var r = l.regle;
        var ope = l.operationSousTraitance;
        bool nonCodee = ope is null || ope.Operation == 999;
        string horsGache = nonCodee ? "O" : ope!.AvecGacheVariable ? "N" : "O";
        decimal pxfp = l.PrixFixe, pxf = l.PrixProp, qp = l.QuantiteProp;
        if (!nonCodee)
        {
            if (pxfp == 0) pxfp = ope!.PrixFixe;
            if (pxf == 0) pxf = ope!.PrixProp;
            if (qp == 0) qp = ope!.QuantiteProp;
        }

        decimal z = 1;
        if (r.UtilisationQuantite) z = T(z * l.Quantite, 9);
        if (r.UtilisationNombre) z = T(z * l.Nombre, 9);
        if (r.UtilisationDiviseur && l.Diviseur > 0) z = T(z / l.Diviseur, 9);

        var (b, bm) = Spprop(l, e, q, e9, "S", horsGache, "", false);
        decimal rsqt, rsm2, valeur;
        if (pxfp > 0 && pxf <= 0)
        {
            // Prix fixe uniquement
            rsm2 = 0;
            rsqt = T(b * z, 3);
            valeur = T(rsqt * pxfp, 2);
        }
        else
        {
            var z206 = T(b * z, 6);
            var s206 = T(bm * z, 6);
            rsqt = qp > 0 ? T(z206 / qp, 3) : T(z206, 3);
            rsm2 = qp > 0 ? T(s206 / qp, 5) : (pxfp > 0 ? T(s206, 5) : H(s206, 5));
            valeur = T(rsqt * pxf, 2) + (pxfp > 0 ? pxfp : 0);
        }
        // Lot S5d : mille plus (SPPIED : TNRSM2 MULT(H) TNPXF)
        return new ResultatLigne(b, bm, rsqt, rsm2, valeur, H(rsm2 * pxf, 2));
    }
}

using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Impressions;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Socle.Documents;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Récapitulatif PDF du devis sans l'IBM i : reprise de DEV100P2 (« EDITION RECAP D'UN DEVIS ») et du fichier
// d'impression DEV100P3, en présentation modernisée (QuestPDF). Analyse : docs/compte-rendu-edition-devis.md.
// Comme DEV100P2, les montants enregistrés par DEV100 (D5000F, D60002) sont relus ; seul le papier est recalculé,
// avec le CALNTR propre à DEV100P2 (différent de celui de DEV100 : tours relus dans D60001, poids au format papier).
// Lot R1 : en-tête, outils, textes libres, papiers et légende des sortes, matières. Lot R2 : ateliers, sous-traitance, livraison. Lot R3 : pied, contre-valeur, récapitulatif total.
// Lot R4 : dossiers précédents, frais annexes, dorure ; le bouton « Récapitulatif » n'appelle plus DEV100NAV.
// =====================================================================
internal sealed class RecapitulatifDevisService(ComplementsDevisDb2 donnees, ReferentielsDevis referentiels)
{
    public async Task<FichierDocument?> EditerAsync(int societe, CleDevis cle, CancellationToken ct)
    {
        var brut = await donnees.LireRecapitulatifAsync(societe, cle, ct);
        if (brut is null) return null;
        var suite = await donnees.LireRecapitulatifSuiteAsync(societe, cle, ct);
        var pied = await donnees.LireRecapitulatifPiedAsync(societe, cle, ct);
        var fin = await donnees.LireRecapitulatifFinAsync(societe, cle, ct);
        var referentiel = await referentiels.ObtenirAsync(societe, ct);
        var cqj = pied is null ? 0 : MethodesPied.CoefficientQuantiteJuste(referentiel.CoefficientsQuantite, brut.TypeProduit,
            pied.Categorie, pied.SousCategorie, (int)pied.Quantite);
        var modele = RecapitulatifDevis.Construire(cle, brut, suite, pied, fin, cqj, referentiel.GetPli, DateTime.Now);
        var pdf = DocumentsPdf.Generer($"Devis {cle.Numero:00000}-{cle.Version}-{cle.Hypothese}.pdf", new DocumentRecapDevis(modele));
        return new FichierDocument(pdf.Nom, pdf.Contenu);
    }
}

// ---------- Modèle du document ----------
internal sealed record ModeleRecapDevis(
    string Titre, string Tiers, string CodeTiers, decimal Quantite, string Designation1, string Designation2,
    string FormatFini, string FormatOuvert, string Profil, DateTime EditeLe, string Fabricant, string Societe, string Norme,
    IReadOnlyList<(string Libelle, string Valeur)> Caracteristiques, IReadOnlyList<string> Coordonnees,
    IReadOnlyList<(string Libelle, string Valeur)> Conditions, IReadOnlyList<string> TexteTechnique,
    IReadOnlyList<LigneOutils> Outils, IReadOnlyList<BlocTexte> Textes,
    IReadOnlyList<LignePapierRecap> Papiers, bool AvecEpaisseur, bool PlaquesDifferentes, IReadOnlyList<LegendeSorte> Legende,
    decimal PoidsUnitaire, decimal PoidsPapier, decimal TotalPapier, decimal TotalPapierMillePlus,
    IReadOnlyList<LigneMatiereRecap> Matieres, decimal TotalMatieres, decimal TotalMatieresMillePlus,
    bool AteliersParElement, IReadOnlyList<AtelierRecap> Ateliers,
    IReadOnlyList<LigneSousTraitanceRecap> SousTraitances, LivraisonRecap? Livraison, PiedRecap? Pied,
    IReadOnlyList<LigneDossierRecap> DossiersPrecedents, IReadOnlyList<RecapFraisAnnexeBrut> FraisAnnexes,
    IReadOnlyList<LigneDorureRecap>? Dorure);

// Dossiers précédents (lot R4), du plus ancien au plus récent
internal sealed record LigneDossierRecap(string Date, string Dossier, string Modele, string Designation, decimal Quantite,
    decimal PrixVente, string Unite, decimal PrixQuantiteSup);

// Dorure (lot R4, AA000Y.PGDEVT pos. 5 = O) : laize, matière, rouleaux, m², avance, métrage, élément
internal sealed record LigneDorureRecap(decimal Laize, string Matiere, decimal Rouleaux, decimal SurfaceM2, decimal Avance,
    decimal Metrage, int Element);

// Pied (lot R3) : frais et majorations, prix de revient, prix de vente avec valeur ajoutée et coefficient
internal sealed record PiedRecap(
    bool MethodeB, IReadOnlyList<LignePiedRecap> Lignes, LignePiedRecap PrixRevient, decimal ValeurAjoutee,
    decimal PourcentValeurAjoutee, string Unite, string Quantite, IReadOnlyList<LignePrixRecap> Prix, string Observations,
    decimal? Coefficient, decimal? Markup, ContreValeurRecap? ContreValeur, IReadOnlyList<LigneRecapTotal> RecapTotal);

// Unitaire : dans l'unité de vente (null : colonne vide, comme DEV100P2)
internal sealed record LignePiedRecap(string Libelle, string Complement, decimal? Unitaire, decimal Total, decimal MillePlus,
    bool Gras = false);

internal sealed record LignePrixRecap(string Libelle, string Coefficient, decimal ValeurAjoutee, decimal PourcentValeurAjoutee,
    decimal Unitaire, decimal Total, decimal UniteSuivante);

internal sealed record ContreValeurRecap(string Monnaie, IReadOnlyList<LignePiedRecap> Lignes);

internal sealed record LigneRecapTotal(string Libelle, decimal Fixes, decimal Variables, decimal Total, decimal MillePlus);

// Ateliers (lot R2) : par section (lignes regroupées) ou par élément (une ligne par opération), selon TPOPT1 pos. 6
internal sealed record AtelierRecap(string Code, string Libelle, IReadOnlyList<GroupeOperationsRecap> Groupes,
    decimal Heures, decimal Cout, decimal CoutMillePlus);

// Groupe : une section (présentation normale, Titre vide) ou un élément (« 01 CARTON FOND »).
// Total : null si le groupe n'a qu'une ligne (DEV100P2 ne l'imprime pas).
internal sealed record GroupeOperationsRecap(string Titre, IReadOnlyList<LigneOperationRecap> Lignes, TotalGroupeRecap? Total);

internal sealed record TotalGroupeRecap(string Libelle, decimal HeuresFixes, decimal Fixes, decimal HeuresVariables,
    decimal Variables, decimal Heures, decimal Cout, decimal CoutMillePlus);

internal sealed record LigneOperationRecap(string Section, string Operation, string Complement, decimal Base, string Temps,
    decimal Cadence, decimal Diviseur, decimal Taux, decimal Heures, decimal Cout, decimal CoutMillePlus);

internal sealed record LigneSousTraitanceRecap(string Designation, decimal Quantite, decimal PrixFixe, decimal PrixProportionnel,
    decimal QuantiteProportionnelle, decimal Cout, decimal CoutMillePlus);

internal sealed record LivraisonRecap(string Texte, decimal Transport, decimal TransportMillePlus);

internal sealed record LigneOutils(int Element, IReadOnlyList<int> Outils);

internal sealed record BlocTexte(int Element, IReadOnlyList<(string Texte, bool Gras)> Lignes);

internal sealed record LignePapierRecap(
    int Element, string Sorte, string SousSorte, int Grammage, string Couleur, string Provenance, string FormatPapier,
    string FormatTirage, int Poses, string NombreOuEpaisseur, string Pages, int Recto, int Verso, int Bascule,
    string Differents, decimal GacheFixe, decimal GacheVariable, decimal FeuillesTirage, decimal FeuillesOuMetres,
    decimal Poids, decimal PrixAchat, string UniteAchat, decimal Cout, decimal CoutMillePlus);

internal sealed record LegendeSorte(string Sorte, string Libelle);

internal sealed record LigneMatiereRecap(string Designation, decimal Quantite, decimal PrixUnitaire, decimal Cout, decimal CoutMillePlus);

// Papier d'un élément recalculé par DEV100P2 (CALNTR l. 4047, CALpdsu l. 3962)
internal sealed record PapierRecap(
    decimal FeuillesTirage, decimal Metrage, decimal Feuilles, decimal Poids, decimal Valeur, decimal ValeurMillePlus);

// ---------- Règles de DEV100P2 (sans base) ----------
internal static class RecapitulatifDevis
{
    private static decimal T(decimal v, int d) => CalculDev100.T(v, d);
    private static decimal H(decimal v, int d) => CalculDev100.H(v, d);

    // Entrées du CALNTR de DEV100P2 (zones de D60001, D5000F et AA0002)
    internal sealed record EntreePapier(
        decimal LargeurPapier, decimal HauteurPapier, decimal HauteurTirage, decimal FeuillesParTour, int Grammage,
        decimal Tours, decimal GacheFixe, decimal GacheVariable, decimal ToursMillePlus, decimal Metrage,
        string FeuilleOuBobine, decimal Conditionnement, string HorsStock, int CodePapier, string Sorte, string Provenance,
        string UniteAchat, decimal PrixAchat, bool Pouces, int MajorationPoids, bool MillePlusParTour, decimal PerteBobine);

    // CALNTR de DEV100P2. Tours = DDNTR (tours avec gâche variable, enregistrés par DEV100), gâche variable = DDGACV
    // sinon DETXGA. Zones RPG : WDPDFP 18,9 ; Z40 5,1 ; WDNTU / WDNTG / WDNTR 8,0 ; XDPDA 9,3 ; WDPDA 7,1 ; WVALP 9,2.
    internal static PapierRecap Papier(EntreePapier p)
    {
        var z32 = 1 + T(p.MajorationPoids / 100m, 2);                                  // Z32 3,2 = 1 + TPMACU / 100

        // Poids d'un tour au format papier (hauteur du tirage si le papier n'en a pas : bobine)
        var hautPapier = p.HauteurPapier == 0 ? p.HauteurTirage : p.HauteurPapier;
        var haum = p.Pouces ? PoucesDevis.HauteurMm(hautPapier, "P") : hautPapier;
        var pdfp = T(T(p.LargeurPapier * haum, 9) / 1_000_000, 9);
        if (p.FeuillesParTour != 0) pdfp = T(pdfp / p.FeuillesParTour, 9);
        pdfp = T(T(T(pdfp * p.Grammage, 9) / 1000, 9) * z32, 9);

        // Tours : utiles + gâche variable (retrouvés depuis DDNTR) + gâche fixe
        var z40 = T(100 + p.GacheVariable, 1);
        decimal ntu, ntg;
        if (z40 != 100) { ntu = T(T(p.Tours / z40, 6) * 100, 0); ntg = p.Tours - ntu; }
        else { ntu = p.Tours; ntg = 0; }
        var ntr = ntu + ntg + p.GacheFixe;
        decimal ntum, ntgm;
        if (p.MillePlusParTour && z40 != 100) { ntum = T(T(p.ToursMillePlus / z40, 0) * 100, 0); ntgm = p.ToursMillePlus - ntum; }
        else { ntum = p.ToursMillePlus; ntgm = 0; }
        var nttm = ntum + ntgm;

        // Métrage proportionnel aux tours avec gâche
        var nml = p.Metrage;
        if (ntu != 0) nml = T(T(ntr / ntu, 6) * p.Metrage, 0);

        var xdpda = T(pdfp * ntr, 3);
        var xdpdam = T(pdfp * nttm, 3);
        decimal feuilles = 0;
        var foub = p.FeuilleOuBobine.Trim();
        if (foub == "F" || p.HauteurPapier > 0)
        {
            // Feuilles : unités de conditionnement entières (sauf papier en stock)
            var nbft = p.FeuillesParTour == 0 ? 1 : p.FeuillesParTour;
            feuilles = T(ntr / nbft, 0);
            if (p.Conditionnement != 0)
            {
                var z156 = T(feuilles / p.Conditionnement, 6);
                var nbcd = T(feuilles / p.Conditionnement, 0);
                var reste = feuilles - nbcd * p.Conditionnement;
                if (reste > 0 && (p.HorsStock == "N" && p.CodePapier != 999999 || p.CodePapier == 999999))
                {
                    nbcd += 1;
                    var koefau = z156 == 0 ? 0 : T(nbcd / z156, 6);
                    xdpda = H(koefau * xdpda, 3);
                }
            }
        }
        else if (p.Conditionnement > p.PerteBobine && p.HauteurTirage > 0 && p.Conditionnement > 1)
        {
            // Bobine : bobines entières
            var mlbob = T(p.Conditionnement - p.PerteBobine, 2);
            var toursDansBobine = T(T(mlbob / (p.HauteurTirage / 1000), 6), 0);
            var metrage = T(T(ntr * p.HauteurTirage, 6) / 1000, 6);
            if (toursDansBobine > 0 && metrage > 0)
            {
                var nbbob = T(ntr / toursDansBobine, 0);
                var reste = ntr - nbbob * toursDansBobine;
                var koefau = T((nbbob * p.Conditionnement + reste * p.HauteurTirage / 1000) / metrage, 6);
                xdpda = T(xdpda * koefau, 3);
            }
        }
        var poids = H(xdpda, 1);

        // Valeur : prix d'achat dans l'unité d'achat (conversion STO141B depuis les kilos)
        decimal valeur = 0, valeurM = 0;
        if (p.Sorte.Trim() != "*" && p.Provenance.Trim() != "C")
        {
            var unite = p.UniteAchat.Trim();
            if (unite == "KG")
            {
                valeur = T(xdpda * p.PrixAchat, 2);
                valeurM = T(xdpdam * p.PrixAchat, 2);
            }
            else if (xdpda > 0)
            {
                var quantite = CalculDev100.ConvertirDepuisKg(xdpda, unite, foub, p.LargeurPapier, p.HauteurPapier, p.Grammage) ?? 0;
                valeur = T(quantite * p.PrixAchat, 2);
                var z156 = T(T(quantite / xdpda, 6) * xdpdam, 6);
                valeurM = T(z156 * p.PrixAchat, 2);
            }
        }
        return new PapierRecap(ntr, nml, feuilles, poids, valeur, valeurM);
    }

    // Poids d'un élément au format ouvert (CALpdsu, l. 3962) : surface × grammage × (1 + TPMACU %) × quantité × nb éléments.
    // Format ouvert : celui de l'élément, sinon (produit plat) calculé par le type de pli (SPFMOU, comme DEV100).
    internal static decimal PoidsFormatOuvert(decimal largeurOuverte, decimal hauteurOuverte, bool pouces, int grammage,
        int majorationPoids, decimal quantite, int nombreElements)
    {
        var z32 = 1 + T(majorationPoids / 100m, 2);
        var haum = pouces ? PoucesDevis.HauteurMm(hauteurOuverte, "P") : T(hauteurOuverte, 0) % 10000;   // HAUM 4,0
        var sufo = T(T(largeurOuverte * haum, 6) / 1_000_000, 6);
        var pdfo = T(T(T(sufo * grammage, 6) / 1000, 6) * z32, 6);
        return T(T(pdfo * quantite, 6) * nombreElements, 6);
    }

    // Mille plus d'une ligne de matière ou de sous-traitance : valeur / quantité × DDRSMP (DDRSM2 = DDRSMP / 100)
    internal static decimal MillePlusLigne(decimal valeur, decimal quantite, decimal resultatMillePlus)
    {
        var rsm2 = resultatMillePlus / 100;
        if (rsm2 <= 0 || quantite == 0) return 0;
        return H(T(valeur / quantite, 4) * rsm2, 2);
    }

    // Matières : une ligne par atelier et référence (rupture RL7 de DEV100P2 sur D60002L3)
    internal static List<LigneMatiereRecap> Matieres(IEnumerable<RecapMatiereBrut> lignes) =>
        lignes.GroupBy(l => (l.Atelier, l.Reference))
            .Select(g =>
            {
                var d = g.Last();
                var libelle = (d.Reference == "999999" ? d.LibelleLigne : d.NomMatiere).Trim();
                return new LigneMatiereRecap($"{libelle} ({d.Reference})", g.Sum(l => l.Quantite), d.PrixUnitaire,
                    g.Sum(l => l.Valeur), g.Sum(l => MillePlusLigne(l.Valeur, l.Quantite, l.ResultatMillePlus)));
            })
            .ToList();

    // Texte libre de l'en-tête : lignes jusqu'à la dernière non vide (spTexte) ; éléments : toutes leurs lignes
    internal static List<BlocTexte> Textes(IEnumerable<RecapTexteBrut> textes) =>
        textes.GroupBy(t => t.Element).OrderBy(g => g.Key)
            .Select(g =>
            {
                var lignes = g.OrderBy(t => t.Ligne).ToList();
                if (g.Key == 0)
                {
                    var derniere = lignes.FindLastIndex(t => t.Texte != "");
                    lignes = lignes.Take(derniere + 1).ToList();
                }
                return new BlocTexte(g.Key, lignes.Select(t => (t.Texte, t.Gras)).ToList());
            })
            .Where(b => b.Lignes.Count > 0)
            .ToList();

    // ------------------------------------------------------------------
    // Construction du modèle
    // ------------------------------------------------------------------
    // ------------------------------------------------------------------
    // Ateliers (lot R2) : boucle des opérations de DEV100P2 (SPDET9 à SPDET, SPTOT5 à SPTOT8, SpEditatel)
    // ------------------------------------------------------------------

    // Base d'une opération (WWTOT 15,3) : base × nombre × quantité × temps / cadence / diviseur ; une zone que la règle
    // de calcul affiche dans sa colonne (CCTPU, CCCAD, CCDIV = O) n'entre pas dans la base.
    internal static decimal BaseOperation(RecapOperationBrut o)
    {
        var w = o.Base;
        if (o.Nombre != 0) w = T(w * o.Nombre, 3);
        if (o.Quantite != 0) w = T(w * o.Quantite, 3);
        if (!o.TempsAffiche && o.Temps != 0) w = T(w * o.Temps, 3);
        if (!o.CadenceAffichee && o.Cadence != 0) w = T(w / o.Cadence, 3);
        if (!o.DiviseurAffiche && o.Diviseur != 0) w = T(w / o.Diviseur, 3);
        return w;
    }

    internal static List<AtelierRecap> Ateliers(IEnumerable<RecapOperationBrut> operations, bool parElement)
    {
        // Ordre de D60002L3 (par section) ou D60002L4 (par élément) ; lecture stable dans l'ordre RELMT, DDLIG
        var triees = parElement
            ? operations.OrderBy(o => o.Atelier, StringComparer.Ordinal).ThenBy(o => o.Element).ThenBy(o => o.Sequence)
                .ThenBy(o => o.Reference, StringComparer.Ordinal).ThenBy(o => o.Regle, StringComparer.Ordinal)
                .ThenBy(o => o.Temps).ThenBy(o => o.Cadence).ThenBy(o => o.Diviseur).ToList()
            : operations.OrderBy(o => o.Atelier, StringComparer.Ordinal).ThenBy(o => o.Reference, StringComparer.Ordinal)
                .ThenBy(o => o.Regle, StringComparer.Ordinal).ThenBy(o => o.Temps).ThenBy(o => o.Cadence)
                .ThenBy(o => o.Diviseur).ToList();

        var ateliers = new List<AtelierRecap>();
        foreach (var at in Consecutifs(triees, o => o.Atelier))
        {
            var groupes = parElement
                ? Consecutifs(at, o => o.Element).Select(GroupeElement).ToList()
                : Consecutifs(at, o => o.Reference.PadRight(3)[..3]).Select(GroupeSection).ToList();
            var lignes = groupes.SelectMany(g => g.Lignes).ToList();
            ateliers.Add(new AtelierRecap(at[0].Atelier, at[0].LibelleAtelier, groupes,
                lignes.Sum(l => l.Heures), lignes.Sum(l => l.Cout), lignes.Sum(l => l.CoutMillePlus)));
        }
        return ateliers;
    }

    // Présentation par élément : une ligne par opération ; « temps » = nombre quand le temps n'est pas affiché (*IN01)
    private static GroupeOperationsRecap GroupeElement(List<RecapOperationBrut> ops)
    {
        var lignes = ops.Select(o =>
        {
            var tps = o.TempsAffiche ? o.Temps : 0;
            return new LigneOperationRecap(o.LibelleSection, o.LibelleOperation, o.Complement, T(BaseOperation(o), 2),
                tps == 0 ? Entier(o.Nombre) : Heures(tps), o.CadenceAffichee ? o.Cadence : 0, o.DiviseurAffiche ? o.Diviseur : 0,
                o.TauxMainOeuvre + o.TauxMachine, o.Resultat, o.Valeur, MillePlusLigne(o.Valeur, o.Resultat, o.ResultatMillePlus));
        }).ToList();
        var titre = $"{ops[0].Element:00}  {ops[0].DesignationElement}".Trim();
        TotalGroupeRecap? total = lignes.Count > 1
            ? new TotalGroupeRecap("", 0, 0, 0, 0, lignes.Sum(l => l.Heures), lignes.Sum(l => l.Cout), lignes.Sum(l => l.CoutMillePlus))
            : null;
        return new GroupeOperationsRecap(titre, lignes, total);
    }

    // Présentation par section : lignes de même clé (atelier, référence, règle, temps, cadence, diviseur) cumulées ;
    // total de section (fixe = lignes sans mille plus, variable = avec) quand la section a plus d'une ligne
    private static GroupeOperationsRecap GroupeSection(List<RecapOperationBrut> ops)
    {
        var lignes = new List<LigneOperationRecap>();
        decimal hFixe = 0, fixe = 0, hVar = 0, variable = 0;
        foreach (var g in Consecutifs(ops, o => (o.Reference, o.Regle, o.Temps, o.Cadence, o.Diviseur)))
        {
            decimal baseCumul = 0, heures = 0, cout = 0, mille = 0;
            foreach (var o in g)
            {
                baseCumul = T(baseCumul + BaseOperation(o), 2);
                heures += o.Resultat;
                cout += o.Valeur;
                mille += MillePlusLigne(o.Valeur, o.Resultat, o.ResultatMillePlus);
                if (mille != 0) { hVar += o.Resultat; variable += o.Valeur; }
                else { hFixe += o.Resultat; fixe += o.Valeur; }
            }
            var d = g[0];
            lignes.Add(new LigneOperationRecap(d.LibelleSection, d.LibelleOperation, d.Complement, baseCumul,
                d.TempsAffiche && d.Temps != 0 ? Heures(d.Temps) : "", d.CadenceAffichee ? d.Cadence : 0,
                d.DiviseurAffiche ? d.Diviseur : 0, d.TauxMainOeuvre + d.TauxMachine, heures, cout, mille));
        }
        var section = ops[0].Reference.PadRight(3)[..3];
        TotalGroupeRecap? total = lignes.Count > 1
            ? new TotalGroupeRecap($"Total sec. {section}", hFixe, fixe, hVar, variable,
                lignes.Sum(l => l.Heures), lignes.Sum(l => l.Cout), lignes.Sum(l => l.CoutMillePlus))
            : null;
        return new GroupeOperationsRecap("", lignes, total);
    }

    // Sous-traitance : une ligne par atelier et référence ; libellé précédé du nom court du fournisseur (B500F.PMOT) ;
    // mille plus = prix proportionnel × DDRSMP / 100 ; prix fixe de la première ligne, prix proportionnel de la dernière
    internal static List<LigneSousTraitanceRecap> SousTraitances(IEnumerable<RecapSousTraitanceBrut> lignes) =>
        Consecutifs(lignes.ToList(), l => (l.Atelier, l.Reference)).Select(g =>
        {
            var d = g[^1];
            var libelle = d.Fournisseur != "" ? $"{d.Fournisseur} {d.LibelleLigne}" : d.LibelleLigne;
            return new LigneSousTraitanceRecap(libelle, g.Sum(l => l.Quantite), g[0].PrixFixe, d.PrixProportionnel,
                d.QuantiteProportionnelle, g.Sum(l => l.Valeur),
                g.Sum(l => l.ResultatMillePlus > 0 ? H(l.PrixProportionnel * l.ResultatMillePlus / 100, 2) : 0));
        }).ToList();

    // Livraison (FINPGM, imprimée seulement si D5000F.DECLAL = A) : « Liv en n fois / n lieux (départements) Facturé …
    // Port … Poids … kg », valeur du transport (D50001.DEMTP1) et mille plus (DEMTPM)
    internal static LivraisonRecap? Livraison(RecapConditionsLivraisonBrut? c, IReadOnlyList<RecapLivraisonBrut> livraisons)
    {
        if (c is null || c.ClauseLivraison != "A") return null;
        var facture = c.TypeFacturation switch { "2" => "en totalité", "3" => "en totalité ME", _ => "par livraison" };
        var port = c.Port switch { "F" => "Franco", "D" => "Dû", "A" => "Avancé", _ => "" };
        var departements = new List<string>();
        foreach (var l in livraisons)
        {
            var dep = l.RaisonSociale != "" && l.CodePostal != "" && l.Ville != "" || l.Departement != "" && l.Bareme != 0
                ? l.Departement
                : l.Adresse != 0 ? l.DepartementAdresse : c.DepartementClient;
            if (!departements.Contains(dep) && departements.Count < 6) departements.Add(dep);
        }
        var poids = livraisons.Sum(l => l.Poids);
        var texte = $"Liv en {c.Fractionnement} fois / {c.Lieux} lieux "
            + (c.Mois > 0 ? $"tous les {c.Mois} mois" : $"({string.Join("/", departements.Where(d => d != ""))})")
            + $"    Facturé {facture}    Port {port}    Poids "
            + (c.Fractionnement > 1 ? $"{(poids * c.Fractionnement).ToString("#,##0", Fr)} kg / " : "")
            + $"{poids.ToString("#,##0", Fr)} kg";
        return new LivraisonRecap(texte, livraisons.Sum(l => l.Transport), livraisons.Sum(l => l.TransportMillePlus));
    }

    // ------------------------------------------------------------------
    // Pied (lot R3) : FINPGM et SpEditPied de DEV100P2. Montants enregistrés par DEV100 ; seuls sont calculés à
    // l'édition les prix dans l'unité de vente, les « autres majorations », la valeur ajoutée et les coefficients.
    // ------------------------------------------------------------------
    private const decimal LeTout = 999999999;   // unité de vente « le tout »

    // SPCNVT : montant du tout → montant dans l'unité de vente (× diviseur / quantité), 9,2
    internal static decimal VersUnite(decimal montant, decimal diviseur, decimal quantite) =>
        montant == 0 || diviseur == LeTout ? montant : quantite == 0 ? 0 : T(T(montant * diviseur, 6) / quantite, 2);

    // SPCNVU : prix dans l'unité de vente → montant du tout (/ diviseur × quantité), 9,2
    internal static decimal VersTout(decimal prix, decimal diviseur, decimal quantite) =>
        prix == 0 || diviseur == LeTout ? prix : diviseur == 0 ? 0 : T(T(prix / diviseur, 6) * quantite, 2);

    // WEPR / WESPR : prix de revient dans l'unité de vente (le tout ou unité inconnue : montant du tout)
    private static decimal RevientUnite(decimal montant, decimal diviseur, decimal quantite) =>
        diviseur > 0 && diviseur != LeTout && quantite > 0 ? T(T(montant / quantite, 6) * diviseur, 2) : montant;

    // Valeur ajoutée = prix − achats (papier, matières, sous-traitance, transport) et pourcentage du prix (MVAPR, PVAPR)
    internal static (decimal Montant, decimal Pourcent) ValeurAjoutee(decimal prix, decimal achats) =>
        prix > 0 ? (prix - achats, T(T((prix - achats) / prix, 6) * 100, 2)) : (0, 0);

    internal static PiedRecap Pied(RecapPiedBrut p, decimal achats, decimal coefficientQuantiteJuste,
        IReadOnlyList<LigneRecapTotal> recapTotal)
    {
        var methodeB = p.Methode == "B";                                                   // *IN15
        var methodeBouE = methodeB || p.Methode == "E";                                    // *IN15 ou *IN16
        decimal div = p.DiviseurUnite, qte = p.Quantite;
        decimal Unite(decimal v) => VersUnite(v, div, qte);

        // Autres majorations (DEMJ) et PRA total (DESPR, méthodes B et E), majoration « quantité juste » (SPCMAJ)
        var demj = p.Majoration + p.Risque + (methodeB ? p.FraisAdministratifs : 0);
        var demjm = p.MajorationM + p.RisqueM;
        decimal despr = 0, desprm = 0;
        if (methodeBouE)
        {
            despr = p.Pra + demj + p.FraisFinanciers + p.FraisStockage + p.MajorationClient + p.FraisManutention;
            desprm = p.PraM + demjm + p.FraisFinanciersM + p.FraisStockageM + p.MajorationClientM + p.FraisManutentionM;
            if (p.MajorationQuantiteJuste)
            {
                var cmaj = T(coefficientQuantiteJuste * p.Pra / 100, 2);
                var cmajm = T(coefficientQuantiteJuste * p.PraM / 100, 2);
                demj += cmaj; demjm += cmajm; despr += cmaj; desprm += cmajm;
            }
        }
        var wepr = RevientUnite(p.Pr, div, qte);
        var wespr = RevientUnite(despr, div, qte);
        var pvm = VersTout(p.PvMini, div, qte);
        var pvc = VersTout(p.PvConseille, div, qte);
        var pvr = VersTout(p.PvRemis, div, qte);

        // Honoraires (DENMHO) : taux appliqué au PV remis (sinon conseillé), ou montant saisi
        decimal honoraires = 0;
        if (p.NomHonoraires != "")
        {
            if (p.TauxHonoraires > 0)
            {
                honoraires = T(pvr * p.TauxHonoraires / 100, 2);
                if (honoraires == 0) honoraires = T(pvc * p.TauxHonoraires / 100, 2);
            }
            else honoraires = p.MontantHonoraires;
        }
        var dontHonoraires = honoraires != 0 ? $"(dont honoraires {honoraires.ToString("#,##0.00", Fr)})" : "";

        var lignes = new List<LignePiedRecap>();
        void Ajouter(string libelle, decimal? unitaire, decimal total, decimal mille, string complement = "")
        {
            if ((unitaire ?? 0) != 0 || total != 0 || mille != 0) lignes.Add(new LignePiedRecap(libelle, complement, unitaire, total, mille));
        }
        if (!methodeB)
        {
            lignes.Add(new LignePiedRecap("PRA devisé", "", Unite(p.Pra), p.Pra, p.PraM, Gras: true));
            Ajouter("Frais de stockage", null, p.FraisStockage, p.FraisStockageM);
            Ajouter("Frais financiers", null, p.FraisFinanciers, p.FraisFinanciersM);
            Ajouter("Majoration selon conditions client", null, p.MajorationClient, p.MajorationClientM);
            Ajouter("Autres majorations", Unite(demj), demj, demjm);
            Ajouter("Frais généraux", Unite(p.FraisGeneraux), p.FraisGeneraux, p.FraisGenerauxM);
            Ajouter("Frais commerciaux", Unite(p.FraisCommerciaux), p.FraisCommerciaux, p.FraisCommerciauxM, dontHonoraires);
        }
        else
        {
            lignes.Add(new LignePiedRecap("Sous-total PRA devisé", "", null, p.Pra, p.PraM, Gras: true));
            Ajouter("Frais de manutention", null, p.FraisManutention, p.FraisManutentionM);
            Ajouter("Frais de stockage", null, p.FraisStockage, p.FraisStockageM);
            Ajouter("Frais financiers", null, p.FraisFinanciers, p.FraisFinanciersM);
            Ajouter("Majoration selon conditions client", null, p.MajorationClient, p.MajorationClientM);
            Ajouter("Autres majorations", null, demj, demjm);
            if (wespr != 0 || despr != 0 || desprm != 0) lignes.Add(new LignePiedRecap("PRA total", "", wespr, despr, desprm, Gras: true));
            Ajouter("Frais généraux", null, p.FraisGeneraux, p.FraisGenerauxM);
            Ajouter("Frais commerciaux", null, p.FraisCommerciaux, p.FraisCommerciauxM, dontHonoraires);
        }

        var (vaPr, pctPr) = ValeurAjoutee(p.Pr, achats);
        string Coef(decimal pv) => wepr > 0 ? $"Coef : {T(pv / wepr, 3).ToString("0.000", Fr)}" : "";
        LignePrixRecap Prix(string libelle, decimal unitaire, decimal total, decimal mille)
        {
            var (va, pct) = ValeurAjoutee(total, achats);
            return new LignePrixRecap(libelle, Coef(unitaire), va, pct, unitaire, total, mille);
        }
        var remisLe = p.JourRemise != 0 ? $" le {p.JourRemise:00}/{p.MoisRemise:00}/{p.AnneeRemise % 100:00}" : "";
        var prix = new List<LignePrixRecap>
        {
            Prix(methodeB && p.PrixDeCession ? "Prix de cession" : "Prix de vente mini", p.PvMini, pvm, p.PvMiniM),
            Prix("Prix de vente conseillé", p.PvConseille, pvc, p.PvConseilleM),
            Prix($"Prix de vente remis{remisLe}", p.PvRemis, pvr, p.PvRemisM),
        };
        decimal? coefficient = methodeB ? (pvr > 0 && despr > 0 ? T(pvr / despr, 3) : 0) : null;
        decimal? markup = methodeB && p.PrixDeCession ? (p.PvMini > 0 ? T(p.PvRemis / p.PvMini, 3) : 0) : null;

        // Contre-valeur dans l'autre monnaie (DEMON ≠ SMON) : 1 € = 6,55957 F
        ContreValeurRecap? contre = null;
        if (p.Monnaie != "" && p.MonnaieSociete != "" && p.Monnaie != p.MonnaieSociete)
        {
            var versFranc = p.Monnaie == "E";
            decimal C(decimal v) => versFranc ? H(v * 6.55957m, 2) : H(v / 6.55957m, 2);
            contre = new ContreValeurRecap(versFranc ? "francs" : "euros",
            [
                new("Prix de revient total", "", C(wepr), C(p.Pr), C(p.PrM)),
                new("Prix de vente mini", "", C(p.PvMini), C(pvm), C(p.PvMiniM)),
                new("Prix de vente conseillé", "", C(p.PvConseille), C(pvc), C(p.PvConseilleM)),
                new($"Prix de vente remis{remisLe}", "", C(p.PvRemis), C(pvr), C(p.PvRemisM)),
            ]);
        }

        return new PiedRecap(methodeB, lignes, new LignePiedRecap("Prix de revient total", "", wepr, p.Pr, p.PrM, Gras: true),
            vaPr, pctPr, p.LibelleUnite, $"{p.Quantite.ToString("#,##0", Fr)}e", prix, p.ObservationsPrix, coefficient, markup,
            contre, recapTotal);
    }

    // Récapitulatif total (AA000Y.PGSTOT = O) : valeur des lignes M / O / S par code de sous-total (table ST : C000F.GTOT,
    // C800F.RSTOT, AZ00F.HSTOT), fixe (sans mille plus) ou variable ; lignes sans code dans « DIVERS … ». Un code absent
    // de la table ST n'est compté nulle part (comme DEV100P2).
    internal static List<LigneRecapTotal> RecapTotal(IReadOnlyList<(string Code, string Libelle)> codes,
        IEnumerable<(char Type, string Code, decimal Valeur, decimal MillePlus)> lignes)
    {
        var postes = codes.Select(c => (c.Code, c.Libelle)).ToList();
        postes.Add(("\u0001M", "DIVERS MATIERES"));
        postes.Add(("\u0001O", "DIVERS OPERATION"));
        postes.Add(("\u0001S", "DIVERS SS-TRAITANCES"));
        var cumuls = postes.Select(_ => new decimal[4]).ToList();   // fixes, variables, total, mille +
        foreach (var l in lignes)
        {
            var i = l.Code != "" ? postes.FindIndex(x => x.Code == l.Code) : postes.FindIndex(x => x.Code == $"\u0001{l.Type}");
            if (i < 0) continue;
            cumuls[i][l.MillePlus != 0 ? 1 : 0] += l.Valeur;
            cumuls[i][2] += l.Valeur;
            cumuls[i][3] += l.MillePlus;
        }
        var recap = postes.Select((x, i) => new LigneRecapTotal(x.Libelle, cumuls[i][0], cumuls[i][1], cumuls[i][2], cumuls[i][3]))
            .Where(r => r.Total != 0).ToList();
        if (recap.Count > 0)
            recap.Add(new LigneRecapTotal("Total", recap.Sum(r => r.Fixes), recap.Sum(r => r.Variables), recap.Sum(r => r.Total),
                recap.Sum(r => r.MillePlus)));
        return recap;
    }

    // ------------------------------------------------------------------
    // Lot R4 : dossiers précédents, dorure (SPDOR)
    // ------------------------------------------------------------------
    internal static List<LigneDossierRecap> DossiersPrecedents(IEnumerable<RecapDossierBrut> dossiers) =>
        dossiers.Select(d => new LigneDossierRecap(
            $"{d.Jour:00}/{d.Mois:00}/{d.Annee % 100:00}", $"{d.Dossier:00000} {d.Cle}".Trim(),
            d.Modele == 0 ? "" : $"{d.Modele:000000}{d.Indice}", d.Designation, d.Quantite, d.PrixVente, d.Unite, d.PrixQuantiteSup))
        .ToList();

    // Laize (× largeur de la matière / 1000 en gestion spéciale) ; métrage = m² / laize en m, par rouleau (MLBOB 8,0)
    internal static LigneDorureRecap Dorure(RecapDorureBrut d)
    {
        var laize = d.GestionSpeciale ? T(d.Laize * (d.LargeurMatiere / 1000), 2) : d.Laize;
        decimal metrage = 0;
        var laizeM = T(laize / 1000, 3);
        if (laizeM != 0)
        {
            metrage = T(T(d.SurfaceM2 / laizeM, 6), 0);
            if (d.Rouleaux > 0) metrage = T(metrage / d.Rouleaux, 0);
        }
        return new LigneDorureRecap(laize, d.Matiere, d.Rouleaux, d.SurfaceM2, d.Avance, metrage, d.Element);
    }

    // Groupes de lignes consécutives de même clé (ruptures du RPG)
    private static List<List<TL>> Consecutifs<TL, TK>(List<TL> lignes, Func<TL, TK> cle)
    {
        var groupes = new List<List<TL>>();
        foreach (var l in lignes)
        {
            if (groupes.Count == 0 || !EqualityComparer<TK>.Default.Equals(cle(groupes[^1][0]), cle(l))) groupes.Add([]);
            groupes[^1].Add(l);
        }
        return groupes;
    }

    // Heures décimales affichées « 1h20 » (EDTWRD ' 0 h ' du RPG : la partie décimale est en centièmes)
    internal static string Heures(decimal h)
    {
        var e = T(h, 0);
        return $"{e:0}h{T((h - e) * 100, 0):00}";
    }

    private static string Entier(decimal v) => v == 0 ? "" : v.ToString("#,##0", Fr);

    internal static ModeleRecapDevis Construire(CleDevis cle, RecapBrut b, RecapSuiteBrut suite, RecapPiedBrut? pied, RecapFinBrut fin,
        decimal coefficientQuantiteJuste, Func<string, int, string, PliImposition?>? plis,
        DateTime maintenant)
    {
        var e = b.Entete;
        var tp = b.TypeProduitParametres ?? new RecapTypeProduitBrut("", "", "", "", 0, "", 0);
        var pouces = PoucesDevis.EstPouces(e.CodeHauteur);                              // DECODH = 'P' (N20 dans DEV100P3)
        var plat = b.TypeProduit is "4" or "5" or "6";                                  // *IN29
        var options = tp.Options.PadRight(50);
        var troisiemeCote = options[2] != 'N' && e.TroisiemeCote != 0;                  // *IN45 : TPOPT1 pos. 3
        var legende = options[10] == 'O';                                               // TPOPT1 pos. 11
        var avecEpaisseur = tp.AvecEpaisseur == "O";                                    // *IN48
        var plaquesDifferentes = b.TypeProduit != "3";                                  // DEV10B31 (sinon DEV10B03)

        string Dim(decimal v) => v.ToString("#,##0.##", Fr);
        string Dim2(decimal v) => v.ToString("#,##0.00", Fr);
        string Hauteur(decimal v) => pouces ? Pouces(v) : Dim(v);
        var formatFini = $"{Dim2(e.LargeurFinie)} x {(pouces ? Pouces(e.HauteurFinie) : Dim2(e.HauteurFinie))}"
            + (troisiemeCote ? $" x {Dim2(e.TroisiemeCote)}" : "") + (pouces ? "" : " mm");
        var formatOuvert = e.LargeurOuverte != 0 && e.HauteurOuverte != 0 ? $"{Dim2(e.LargeurOuverte)} x {Dim2(e.HauteurOuverte)}" : "";

        // Tiers
        var tiers = b.Tiers;
        var nomTiers = tiers is null ? "" : $"{tiers.FormeJuridique} {tiers.Nom}".Trim();
        var codeTiers = e.Prospect == 0 ? $"C{e.Client:0000000}" : $"P{e.Prospect:00000}";

        // Caractéristiques (colonne de gauche de l'en-tête)
        var carac = new List<(string, string)>
        {
            ("Catégorie", $"{e.Categorie}  {b.LibelleCategorie}".Trim()),
            ("Sous-catégorie", $"{e.SousCategorie}  {b.LibelleSousCategorie}".Trim()),
        };
        if (e.DossierPrecedent != 0) carac.Add(("Dossier précédent", e.DossierPrecedent.ToString()));
        carac.Add(("Réf. imprimé", e.RefImprime));
        if (e.Modele != 0) carac.Add(("Modèle", e.Modele.ToString("000000")));
        carac.Add(("Emballage par", e.Emballage.ToString("#,##0", Fr)));
        var cahiers = e.NombreCahiers.ToString() + (tp.AvecCartes == "O" ? $" + {e.NombreCartes}" : "");
        carac.Add((tp.LibelleNombreCahiers == "" ? "Nombre d'éléments" : tp.LibelleNombreCahiers, cahiers));
        if (e.Etude != 0) carac.Add(("Étude n°", $"{e.Etude}  {b.Etude}".Trim()));

        // Coordonnées (colonne de droite) : contact + portable, adresse, téléphone, fax, e-mail
        var contact = b.Contact;
        var coord = new List<string>();
        var nomContact = $"{e.Contact} {contact?.Portable}".Trim();
        if (nomContact != "") coord.Add(nomContact);
        if (tiers is not null)
        {
            coord.AddRange(new[] { tiers.Rue1, tiers.Rue2, $"{tiers.CodePostal}  {tiers.Ville}".Trim() }.Where(x => x != ""));
            var tel = b.Adresse?.Tel is { Length: > 0 } t1 ? t1 : contact?.Telephone is { Length: > 0 } t2 ? t2 : tiers.Telephone;
            var fax = b.Adresse?.Fax is { Length: > 0 } f1 ? f1 : contact?.Fax is { Length: > 0 } f2 ? f2 : tiers.Fax;
            var telFax = string.Join("    ", new[] { tel == "" ? "" : $"Téléphone {tel}", fax == "" ? "" : $"Fax {fax}" }.Where(x => x != ""));
            if (telFax != "") coord.Add(telFax);
            var email = contact?.Email is { Length: > 0 } m ? m : tiers.Email;
            if (email != "") coord.Add($"E-mail {email}");
        }

        // Conditions : règlement, représentant, commission, honoraires, ristourne, escompte
        var cond = new List<(string, string)>();
        if (tiers is not null)
        {
            var reglement = tiers.ModeReglement;
            if (tiers.NombreJours != 0) reglement += $" à {tiers.NombreJours} j";
            if (tiers.JourLe != 0) reglement += $" le {tiers.JourLe}";
            if (tiers.Arrete != 0) reglement += $" arrêté {tiers.Arrete}";
            cond.Add(("Règlement", reglement.Trim()));
        }
        if (e.Escompte != 0) cond.Add(("Escompte", $"{e.Escompte:0.00} %"));
        cond.Add(("Représentant", $"{e.Representant:000}  {b.Representant}".Trim()));
        if (e.TauxCommission != 0) cond.Add(("Commission", $"{e.TauxCommission:0.00} %"));
        if (e.NomHonoraires != "")
            cond.Add(("Honoraires", e.TauxHonoraires != 0
                ? $"{e.NomHonoraires}  {e.TauxHonoraires:0.00} %" : $"{e.NomHonoraires}  {Montant(e.MontantHonoraires)}"));
        if (e.Ristourne != 0) cond.Add(("Ristourne", $"{e.Ristourne:0.00} %"));

        // Outils
        var outils = b.Outils.Where(o => o.Outil1 != 0 || o.Outil2 != 0 || o.Outil3 != 0)
            .Select(o => new LigneOutils(o.Element, new[] { o.Outil1, o.Outil2, o.Outil3 }.Where(x => x != 0).ToList()))
            .ToList();

        // Papiers
        var papiers = new List<LignePapierRecap>();
        var sortes = new List<(string Cle, string Libelle, int Nature, string LibelleNature, List<int> Codes)>();
        decimal poidsPapier = 0, totalPapier = 0, totalPapierM = 0, poidsOuvert = 0;
        foreach (var d in b.Elements)
        {
            var avecPapier = d.Sorte.Trim() != "*";
            var gacv = d.GacheVariable != 0 ? d.GacheVariable : e.TauxGache;
            PapierRecap? pr = null;
            if (avecPapier)
            {
                pr = Papier(new EntreePapier(d.LargeurPapier, d.HauteurPapier, d.HauteurTirage, d.FeuillesParTour, d.Grammage,
                    d.Tours, d.GacheFixe, gacv, d.ToursMillePlus, d.Metrage, d.FeuilleOuBobine, d.Conditionnement, d.HorsStock,
                    d.CodePapier, d.Sorte, d.Provenance, d.UniteAchat, d.PrixAchat, pouces, tp.MajorationPoids,
                    tp.MillePlus == "O", tp.PerteBobine));
                poidsPapier += pr.Poids;
                totalPapier += pr.Valeur;
                totalPapierM += pr.ValeurMillePlus;

                // Poids unitaire : format ouvert de l'élément, sinon calculé par le type de pli (produit plat)
                decimal lrfo = d.LargeurOuverte, hafo = d.HauteurOuverte;
                if (lrfo == 0 && hafo == 0 && plat)
                {
                    var (lrff, haff) = d.LargeurFinie == 0 && d.HauteurFinie == 0
                        ? (e.LargeurFinie, e.HauteurFinie) : (d.LargeurFinie, d.HauteurFinie);
                    var fo = FormatOuvertPli.Calculer(T(lrff, 0) % 10000, T(haff, 0) % 10000, d.Pli, d.Pages, d.TailleFondPerdu,
                        d.Depassant, d.TailleDepassant, plis);
                    (lrfo, hafo) = (fo.Largeur, fo.Hauteur);
                }
                poidsOuvert += PoidsFormatOuvert(lrfo, hafo, pouces, d.Grammage, tp.MajorationPoids,
                    d.QuantiteElement != 0 ? d.QuantiteElement : e.Quantite, d.NombreElements);

                if (legende)
                {
                    var cleSorte = $"{d.Sorte,-6}{d.SousSorte}";
                    var s = sortes.FirstOrDefault(x => x.Cle == cleSorte);
                    if (s.Cle is null)
                    {
                        s = (cleSorte, $"{d.LibelleSorte}  {d.LibelleSousSorte}".Trim(), d.Nature, d.LibelleNature, new List<int>());
                        sortes.Add(s);
                    }
                    if (!s.Codes.Contains(d.CodePapier)) s.Codes.Add(d.CodePapier);
                }
            }
            var bobine = d.HauteurPapier == 0;                                               // *IN21 = DDHAFP ≠ 0
            papiers.Add(new LignePapierRecap(
                d.Element, avecPapier ? d.Sorte : "", avecPapier ? d.SousSorte : "", d.Grammage, d.Couleur, d.Provenance,
                avecPapier ? (bobine ? Dim(d.LargeurPapier) : $"{Dim(d.LargeurPapier)} x {Hauteur(d.HauteurPapier)}") : "",
                $"{Dim(d.LargeurTirage)} x {Hauteur(d.HauteurTirage)}",
                d.Poses, avecEpaisseur ? $"{d.Epaisseur} {d.UniteEpaisseur}".Trim() : d.NombreElements.ToString(),
                avecEpaisseur ? "" : d.Pages.ToString(), d.CouleursRecto, d.CouleursVerso, d.CouleursBascule,
                plaquesDifferentes ? $"{d.PlaquesDifferentes} {d.ClichesDifferents}" : "",
                d.GacheFixe, gacv, pr?.FeuillesTirage ?? 0, pr is null ? 0 : bobine ? pr.Metrage : pr.Feuilles,
                pr?.Poids ?? 0, d.PrixAchat, d.UniteAchat, pr?.Valeur ?? 0, pr?.ValeurMillePlus ?? 0));
        }
        var poidsUnitaire = e.Quantite == 0 ? 0 : T(T(poidsOuvert / e.Quantite, 4) * 1000, 3);   // TPPDSU 9,4 ; TPPDS2 9,3

        var legendeSortes = sortes.Select(s =>
        {
            var texte = $"{s.Libelle} codes : {string.Join(" ", s.Codes)}";
            if (s.LibelleNature != "") texte += $" ({s.Nature} {s.LibelleNature})";
            return new LegendeSorte(s.Cle.Trim(), texte);
        }).ToList();

        var matieres = Matieres(b.Matieres);
        var sousTraitances = SousTraitances(suite.SousTraitances);
        var livraison = Livraison(suite.ConditionsLivraison, suite.Livraisons);

        // Achats déduits pour la valeur ajoutée (WTDETF) : papier, matières, sous-traitance, transport
        var achats = totalPapier + matieres.Sum(m => m.Cout) + sousTraitances.Sum(l => l.Cout) + (livraison?.Transport ?? 0);
        var recapTotal = pied is null ? new List<LigneRecapTotal>() : RecapTotal(pied.CodesSousTotaux,
            b.Matieres.Select(l => ('M', l.CodeSousTotal, l.Valeur, MillePlusLigne(l.Valeur, l.Quantite, l.ResultatMillePlus)))
            .Concat(suite.Operations.Select(o => ('O', o.CodeSousTotal, o.Valeur, MillePlusLigne(o.Valeur, o.Resultat, o.ResultatMillePlus))))
            .Concat(suite.SousTraitances.Select(l => ('S', l.CodeSousTotal, l.Valeur,
                l.ResultatMillePlus > 0 ? H(l.PrixProportionnel * l.ResultatMillePlus / 100, 2) : 0))));

        return new ModeleRecapDevis(
            $"Devis {cle.Numero:00000}/{cle.Version}/{cle.Hypothese} du {e.Jour:00}/{e.Mois:00}/{e.Annee % 100:00}"
                + (cle.TypeCout == "T" ? "  (devis type)" : ""),
            nomTiers, codeTiers, e.Quantite, e.Designation1, e.Designation2, formatFini, formatOuvert, e.Profil, maintenant,
            e.Fabricant, b.LibelleSociete, e.Norme, carac, coord, cond,
            b.TexteTechnique.Where(t => t != "").ToList(), outils, Textes(b.Textes),
            papiers, avecEpaisseur, plaquesDifferentes, legendeSortes, poidsUnitaire, poidsPapier, totalPapier, totalPapierM,
            matieres, matieres.Sum(m => m.Cout), matieres.Sum(m => m.CoutMillePlus),
            options[5] == 'O', Ateliers(suite.Operations, options[5] == 'O'), sousTraitances, livraison,
            pied is null ? null : Pied(pied, achats, coefficientQuantiteJuste, pied.RecapTotal == "O" ? recapTotal : []),
            DossiersPrecedents(fin.DossiersPrecedents), fin.FraisAnnexes,
            pied is not null && pied.OptionsEdition.PadRight(8)[4] == 'O' ? fin.Dorure.Select(Dorure).ToList() : null);
    }

    private static readonly System.Globalization.CultureInfo Fr = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");

    private static string Montant(decimal v) => v.ToString("#,##0.00", Fr);

    // Hauteur en pouces et sixièmes (zone stockée 114 = 11" 4/6, EDTWRD '   "')
    private static string Pouces(decimal zone)
    {
        var hau = PoucesDevis.Hau(zone);
        var p = T(hau, 0);
        return $"{p}\"{(hau - p) * 10:0}";
    }
}

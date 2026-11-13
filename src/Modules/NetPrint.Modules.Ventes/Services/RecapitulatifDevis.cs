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
// Lot R1 : en-tête, outils, textes libres, papiers et légende des sortes, matières.
// =====================================================================
internal sealed class RecapitulatifDevisService(ComplementsDevisDb2 donnees, ReferentielsDevis referentiels)
{
    public async Task<FichierDocument?> EditerAsync(int societe, CleDevis cle, CancellationToken ct)
    {
        var brut = await donnees.LireRecapitulatifAsync(societe, cle, ct);
        if (brut is null) return null;
        var referentiel = await referentiels.ObtenirAsync(societe, ct);
        var modele = RecapitulatifDevis.Construire(cle, brut, referentiel.GetPli, DateTime.Now);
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
    IReadOnlyList<LigneMatiereRecap> Matieres, decimal TotalMatieres, decimal TotalMatieresMillePlus);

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
    internal static ModeleRecapDevis Construire(CleDevis cle, RecapBrut b, Func<string, int, string, PliImposition?>? plis,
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

        return new ModeleRecapDevis(
            $"Devis {cle.Numero:00000}/{cle.Version}/{cle.Hypothese} du {e.Jour:00}/{e.Mois:00}/{e.Annee % 100:00}"
                + (cle.TypeCout == "T" ? "  (devis type)" : ""),
            nomTiers, codeTiers, e.Quantite, e.Designation1, e.Designation2, formatFini, formatOuvert, e.Profil, maintenant,
            e.Fabricant, b.LibelleSociete, e.Norme, carac, coord, cond,
            b.TexteTechnique.Where(t => t != "").ToList(), outils, Textes(b.Textes),
            papiers, avecEpaisseur, plaquesDifferentes, legendeSortes, poidsUnitaire, poidsPapier, totalPapier, totalPapierM,
            matieres, matieres.Sum(m => m.Cout), matieres.Sum(m => m.CoutMillePlus));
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

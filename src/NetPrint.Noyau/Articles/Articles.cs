using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Noyau.Articles;

// =====================================================================
// Article (GestionArticles, FEN_GestionArticles et FEN_SaisieArticle) : recherche multicritère, fiche, modification des
// zones d'identité et de vente, clôture et réactivation (droits par IDroits : DroitsNoyau, ex-SPF010, R3).
// Table SPF010 (clé : article sur 15 + indice sur 2). Pas de suppression physique : statut AREMPL N actif, O remplacé,
// C clôturé (R10). Les parties stock, production et qualité de la fiche relèvent de leurs modules (rétro-doc § 11).
// =====================================================================
public interface IArticles
{
    // RegleMetierException si aucun critère ou critères incompatibles (R1, R2)
    Task<ResultatRecherche<ArticleResume>> RechercherAsync(CriteresRechercheArticles criteres, CancellationToken ct = default);

    // null si l'article n'existe pas
    Task<FicheArticle?> LireAsync(string article, string indice, CancellationToken ct = default);

    Task<DroitsArticle> DroitsAsync(CancellationToken ct = default);

    // Saisie initialisée avec l'article ; null s'il n'existe pas
    Task<ModificationArticle?> PreparerModificationAsync(string article, string indice, CancellationToken ct = default);

    // RegleMetierException : droit refusé, saisie incorrecte, article modifié entre-temps par un autre poste
    Task ModifierAsync(ModificationArticle modification, CancellationToken ct = default);

    // Listes déroulantes de la saisie (unités de vente, codes douaniers)
    Task<ListesSaisieArticle> ListesSaisieAsync(CancellationToken ct = default);

    // Champs d'un modèle d'étiquette pour le client de l'article (modèle du client, sinon modèle commun) ; vide si le modèle n'existe pas
    Task<IReadOnlyList<ChampEtiquette>> ChampsEtiquetteAsync(string modele, int compteGeneral, int compteClient, CancellationToken ct = default);

    // R10 : refusée avec du stock, une réservation, une quantité commandée, ou pour un composant de nomenclature
    Task CloturerAsync(string article, string indice, CancellationToken ct = default);

    // Un article clôturé redevient actif (AREMPL 'N', même s'il était remplacé avant sa clôture : le statut précédent n'est pas conservé)
    Task ReactiverAsync(string article, string indice, CancellationToken ct = default);
}

public enum TypeArticle { Tous, Negoce, ProduitFini, SemiFini }

public sealed class CriteresRechercheArticles
{
    // Code et référence imprimée : début du code, ou « *texte » = contient
    public string Article { get; set; } = "";
    public string ReferenceImprimee { get; set; } = "";
    // Chaque mot dans la désignation ou les descriptions commerciale et technique ; « mot* » = commence par
    public string Designation { get; set; } = "";
    public int? CompteGeneral { get; set; }
    public int? CompteClient { get; set; }
    public string Famille { get; set; } = "";
    public string SousFamille { get; set; } = "";
    public string CodeStat1 { get; set; } = "";
    public string CodeStat2 { get; set; } = "";
    public string CodeStat3 { get; set; } = "";
    public decimal? LargeurFini { get; set; }
    public decimal? HauteurFini { get; set; }
    public decimal? TroisiemeCote { get; set; }
    public decimal? LargeurOuvert { get; set; }
    public decimal? HauteurOuvert { get; set; }
    public int? Produit { get; set; }
    public string Ean { get; set; } = "";              // commence par
    public string NumeroBox { get; set; } = "";
    public string Marche { get; set; } = "";
    public string Norme { get; set; } = "";
    public string[] Classements { get; set; } = ["", "", "", "", ""];   // AFORM1 à AFORM5
    public string Approvisionneur { get; set; } = "";
    public TypeArticle Type { get; set; } = TypeArticle.Tous;
    public string CodeOnglet { get; set; } = "";
    public string Fabricant { get; set; } = "";
    public int? Process { get; set; }
    public int? Commande { get; set; }
    public string CleCommande { get; set; } = "";
    public int? Of { get; set; }
    public string CleOf { get; set; } = "";
    public DateOnly? SansCommandeNiOfDepuis { get; set; }
    // Par défaut : actifs et gérés en stock seulement (R1)
    public bool AvecRemplaces { get; set; }
    public bool AvecClotures { get; set; }
    public bool AvecNonGeres { get; set; }

    public CriteresRechercheArticles Copier()
    {
        var c = (CriteresRechercheArticles)MemberwiseClone();
        c.Classements = [.. Classements];
        return c;
    }
}

public sealed record ArticleResume(
    string Article, string Indice, string ReferenceImprimee, string Designation, CodeTiers Client, string Famille, string SousFamille,
    string FormatFini, string FormatOuvert, string Unite, decimal PrixVente, string Type, string Statut, int Produit, bool GereEnStock);

// Fiche article : identité (noyau), vente, conditionnement, descriptions, stock et navigateur (consultation)
public sealed record FicheArticle(
    string Article, string Indice, string Type, string Statut, string Designation, string ReferenceImprimee, string ReferenceColorimetrie,
    CodeTiers Client, CodeTiers Produit, CodeTiers Famille, CodeTiers SousFamille, CodeTiers Unite, string TypeFacturation,
    decimal PrixVente, decimal PrixRevient, DateOnly? DatePrixRevient, decimal PrixCession, int CompteAchat, int CompteVente,
    CodeTiers Stat1, CodeTiers Stat2, CodeTiers Stat3, IReadOnlyList<string> Classements, CodeTiers Norme, string Ean, string AutreCode,
    string CodeDouanier, string NumeroBox, string Marche, CodeTiers Fabricant, CodeTiers Process, int Formule, string FormatFini,
    string FormatOuvert, string UniteFormat, IReadOnlyList<string> DescriptionCommerciale, IReadOnlyList<string> DescriptionTechnique,
    string TypeEmballage, int EmballagePar, int UcParCarton, int UcParPalette, decimal PoidsUc, decimal PoidsExemplaire,
    bool FractionnableCommande, bool FractionnableLivraison, string GestionUnite, CodeTiers MatiereUc, CodeTiers MatierePalette,
    IReadOnlyList<string> RemarquesConditionnement, bool GereEnStock, int StockAlerte, int QuantiteReappro, int MiniLivraison,
    string Approvisionneur, string Emplacement, string CodeOnglet, string ReferenceClassement, string LibelleClassement,
    DateOnly? DerniereCommande, DateOnly? DerniereFabrication, string DernierDossier, CodeTiers AncienArticle, int Devis,
    int NombreEvenements, int NombreDocuments, bool EstCloture);

// Article et indice tels qu'ils sont enregistrés dans SPF010 (clé commune à la fiche et aux annexes des modules)
public static class CodesArticle
{
    public static string Normaliser(string code) => code.Trim().ToUpperInvariant();
}

// Libellés des codes (FEN_GestionArticles, FEN_SaisieArticle)
public static class LibellesArticle
{
    public static string Type(string code) => code switch { "1" => "Négoce", "2" => "Produit fini client", "3" => "Semi-fini", _ => code };

    public static string Statut(string code) => code switch { "O" => "Remplacé", "C" => "Clôturé", _ => "" };

    public static string TypeFacturation(string code) => code switch
    {
        "1" => "À chaque livraison", "2" => "En totalité", "3" => "En totalité, multi-échéance", _ => code,
    };

    public static string TypeEmballage(string code) => code switch
    {
        "T" => "Barquette", "B" => "Bobine", "C" => "Carton", "F" => "Filtainer", "Q" => "Palette", "P" => "Paquet", "R" => "Rouleau",
        "S" => "Sans conditionnement", _ => code,
    };

    public static string GestionUnite(string code) => code switch
    {
        "1" => "SSCC, BL automatique", "2" => "Palette, BL manuel", _ => "",
    };

    public static string UniteFormat(string code) => code switch { "M" => "mm", "P" => "pouces", _ => code };
}

internal sealed class ArticlesService(ArticlesDb2 donnees, IUtilisateurCourant utilisateur, IDroits droits) : IArticles
{
    public async Task<ResultatRecherche<ArticleResume>> RechercherAsync(CriteresRechercheArticles criteres, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var c = Normaliser(criteres);
        Controler(c);
        return await donnees.RechercherAsync(u.Societe, c, ct);
    }

    public async Task<FicheArticle?> LireAsync(string article, string indice, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await donnees.LireAsync(u.Societe, CodesArticle.Normaliser(article), CodesArticle.Normaliser(indice), ct);
    }

    // Les deux droits en une seule lecture (programme SPF010 lu une fois), pour griser les boutons de l'écran
    public async Task<DroitsArticle> DroitsAsync(CancellationToken ct = default)
    {
        var permis = await droits.DroitsAsync([DroitsNoyau.ModifierArticles, DroitsNoyau.CloturerArticles], ct);
        return new DroitsArticle(
            Modification: permis.Contains(DroitsNoyau.ModifierArticles),
            Cloture: permis.Contains(DroitsNoyau.CloturerArticles));
    }

    public async Task<ModificationArticle?> PreparerModificationAsync(string article, string indice, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await donnees.PreparerModificationAsync(u.Societe, CodesArticle.Normaliser(article), CodesArticle.Normaliser(indice), ct);
    }

    public async Task ModifierAsync(ModificationArticle m, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await droits.ExigerAsync(DroitsNoyau.ModifierArticles, "Vous n'êtes pas autorisé à modifier les articles.", ct);
        NormaliserSaisie(m);
        var (controle, zone) = await donnees.NomsDeFichierAsync(u.Societe, ct);
        var modifiees = ArticlesDb2.ZonesModifiees(m);
        var colonnes = modifiees.Select(z => z.Colonne).ToHashSet();
        ControlerSaisie(m, controleReference: controle && zone == "2", colonnes);
        if ((colonnes.Contains("AEMBP") || colonnes.Contains("ANPAL"))
            && (m.EmballageBloque || await donnees.SurPreBlAsync(u.Societe, m.Article, m.Indice, ct)))
            throw new RegleMetierException("L'article est sur un pré-BL en cours : « emballage par » et « UC par palette » ne se modifient pas.");
        if (await donnees.CodesInconnusAsync(u.Societe, m, colonnes, ct) is [var inconnu, ..]) throw new RegleMetierException(inconnu);
        if (!await donnees.ModifierAsync(u.Societe, m, modifiees, AnnexesModifiees(m), ct))
            throw new RegleMetierException("L'article a été modifié par un autre poste depuis son ouverture : rouvrez-le pour voir ses valeurs actuelles.");
    }

    public async Task<ListesSaisieArticle> ListesSaisieAsync(CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await donnees.ListesSaisieAsync(u.Societe, ct);
    }

    public async Task<IReadOnlyList<ChampEtiquette>> ChampsEtiquetteAsync(string modele, int compteGeneral, int compteClient, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await donnees.ChampsEtiquetteAsync(u.Societe, modele.Trim(), compteGeneral, compteClient, ct);
    }

    // Prévision (SPF012) et valeurs d'étiquette (SPF015) à écrire : seulement si elles diffèrent de celles lues à l'ouverture.
    // Même modèle : valeurs lues comparées comme elles seraient réécrites (une valeur égale à celle du modèle ne compte pas) ;
    // autre modèle : la ligne lue est remplacée dès qu'elle diffère (retirer le modèle supprime ses valeurs)
    internal static AnnexesModifiees AnnexesModifiees(ModificationArticle m)
    {
        var prevision = (m.MoisPrevision, m.MiniFabrication) != (m.PrevisionLue ?? (0, 0));
        var valeurs = ModificationArticle.ValeursPropres(m.ChampsEtiquette, m.ValeursEtiquette);
        var memeModele = m.ModeleEtiquette == (Convert.ToString(m.Origine.GetValueOrDefault("AMODLE"))?.Trim() ?? "");
        var lues = memeModele ? ModificationArticle.ValeursPropres(m.ChampsEtiquette, m.ValeursEtiquetteLues)
            : m.ValeursEtiquetteLues is { } l && l.Any(v => v != "") ? l : null;
        var etiquette = !(valeurs ?? []).SequenceEqual(lues ?? []);
        return new(prevision, etiquette, valeurs);
    }

    public async Task CloturerAsync(string article, string indice, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await droits.ExigerAsync(DroitsNoyau.CloturerArticles, "Vous n'êtes pas autorisé à clôturer les articles.", ct);
        (article, indice) = (CodesArticle.Normaliser(article), CodesArticle.Normaliser(indice));
        var (stock, composant) = await donnees.EmpechementsClotureAsync(u.Societe, article, indice, ct);
        if (stock) throw new RegleMetierException("Impossible de clôturer cet article : stock > 0 ou réservation en cours.");
        if (composant) throw new RegleMetierException("Impossible de clôturer cet article : cet article est un composant.");
        if (!await donnees.ChangerStatutAsync(u.Societe, article, indice, ["N", " ", "O"], "C", ct))
            throw new RegleMetierException("L'article n'existe pas ou est déjà clôturé.");
    }

    public async Task ReactiverAsync(string article, string indice, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        await droits.ExigerAsync(DroitsNoyau.ModifierArticles, "Vous n'êtes pas autorisé à modifier les articles.", ct);
        if (!await donnees.ChangerStatutAsync(u.Societe, CodesArticle.Normaliser(article), CodesArticle.Normaliser(indice), ["C"], "N", ct))
            throw new RegleMetierException("L'article n'existe pas ou n'est pas clôturé.");
    }

    // Codes en majuscules, textes sans espaces de fin
    internal static void NormaliserSaisie(ModificationArticle m)
    {
        static string Code(string x) => x.Trim().ToUpperInvariant();
        m.Designation = m.Designation.Trim();
        (m.ReferenceImprimee, m.ReferenceColorimetrie, m.Unite) = (m.ReferenceImprimee.Trim(), m.ReferenceColorimetrie.Trim(), Code(m.Unite));
        (m.CodeStat1, m.CodeStat2, m.CodeStat3, m.Norme) = (Code(m.CodeStat1), Code(m.CodeStat2), Code(m.CodeStat3), Code(m.Norme));
        m.Classements = [.. m.Classements.Select(c => c.Trim())];
        (m.Ean, m.AutreCode, m.CodeDouanier, m.Marche) = (m.Ean.Trim(), m.AutreCode.Trim(), m.CodeDouanier.Trim(), m.Marche.Trim());
        (m.UniteFormat, m.AncienArticle, m.AncienIndice, m.ExpressionTranches) =
            (Code(m.UniteFormat), Code(m.AncienArticle), Code(m.AncienIndice), Code(m.ExpressionTranches));
        (m.NumeroBox, m.SousTraitance, m.UniteConditionnement, m.PlanPalettisation) =
            (Code(m.NumeroBox), Code(m.SousTraitance), Code(m.UniteConditionnement), Code(m.PlanPalettisation));
        m.ObservationsConditionnement = [.. m.ObservationsConditionnement.Select(x => x.Trim())];
        m.ObservationsPalette = [.. m.ObservationsPalette.Select(x => x.Trim())];
        m.RemarquesConditionnement = [.. m.RemarquesConditionnement.Select(x => x.Trim())];
        (m.ObservationCloisons, m.ObservationIntercalaires, m.Calage) = (m.ObservationCloisons.Trim(), m.ObservationIntercalaires.Trim(), m.Calage.Trim());
        // Onglets « Qualité », « Appro/Stock », « Navigateur », « Étiquettes », « BAG » (emplacement et modèle d'étiquette gardent
        // leur casse : le WinDev les compare tels quels)
        (m.FicheSpecClient, m.ObservationSpecInterne, m.Emplacement, m.GestionUnite) =
            (m.FicheSpecClient.Trim(), m.ObservationSpecInterne.Trim(), m.Emplacement.Trim(), Code(m.GestionUnite));
        // Initiales et onglet en majuscules : la recherche d'articles les compare ainsi
        (m.InitialesApprovisionneur, m.OngletNavigateur, m.ReferenceClassement, m.LibelleClassement) =
            (Code(m.InitialesApprovisionneur), Code(m.OngletNavigateur), m.ReferenceClassement.Trim(), m.LibelleClassement.Trim());
        m.ModeleEtiquette = m.ModeleEtiquette.Trim();
        m.ValeursEtiquette = [.. m.ValeursEtiquette.Select(x => x.Trim())];
        m.ObservationsBag = [.. m.ObservationsBag.Select(x => x.Trim())];
        static string Texte(string t) => string.Join('\n', ModificationArticle.Lignes(t).Select(l => l.TrimEnd())).TrimEnd('\n');
        (m.DescriptionCommerciale, m.DescriptionTechnique) = (Texte(m.DescriptionCommerciale), Texte(m.DescriptionTechnique));
    }

    // Controle de FEN_SaisieArticle (partie identité et vente) ; longueurs et tailles des zones SPF010. modifiees : zones changées
    // (null : toutes) ; une zone ancienne non touchée qui ne respecte pas une règle n'empêche pas l'enregistrement
    internal static void ControlerSaisie(ModificationArticle m, bool controleReference, ISet<string>? modifiees = null)
    {
        bool Change(string zone) => modifiees is null || modifiees.Contains(zone);
        if (Change("ADES") && m.Designation == "") throw new RegleMetierException("La désignation doit être renseignée.");
        if (Change("AUNITE") && m.Unite == "") throw new RegleMetierException("L'unité de vente doit être renseignée.");
        // Prix NUMERIC(9, 2) : moins de 10 millions, deux décimales au plus
        foreach (var (prix, zone) in new[] { (m.PrixVente, "APVENT"), (m.PrixRevient, "APRVT") })
            if (Change(zone) && (prix >= 10_000_000 || decimal.Round(prix, 2) != prix))
                throw new RegleMetierException("Un prix doit être inférieur à 10 000 000 avec deux décimales au plus.");
        if (Change("ARFIMP") && controleReference && m.ReferenceImprimee.IndexOfAny(['|', ':', '\\', '/', '*', '?', '"', '<', '>']) >= 0)
            throw new RegleMetierException("La référence imprimé ne doit pas contenir les caractères | : \\ / * ? \" < >");
        if (m.PrixVente < 0 || m.PrixRevient < 0) throw new RegleMetierException("Les prix ne peuvent pas être négatifs.");
        foreach (var (texte, longueur, libelle) in new[]
                 {
                     (m.Designation, 40, "La désignation"), (m.ReferenceImprimee, 15, "La référence imprimée"), (m.ReferenceColorimetrie, 15, "La référence colorimétrie"),
                     (m.Ean, 18, "Le code EAN"), (m.AutreCode, 20, "L'autre code article"), (m.CodeDouanier, 25, "Le code douanier"), (m.Marche, 20, "Le n° de marché"),
                 })
            if (texte.Length > longueur) throw new RegleMetierException($"{libelle} ne peut dépasser {longueur} caractères.");
        if (m.Classements.Length != 5 || m.Classements.Any(c => c.Length > 15)) throw new RegleMetierException("Un classement ne peut dépasser 15 caractères.");
        ControlerZones(m, Change);
        foreach (var (texte, libelle) in new[] { (m.DescriptionCommerciale, "commerciale"), (m.DescriptionTechnique, "technique") })
        {
            var lignes = ModificationArticle.Lignes(texte);
            if (texte != "" && (lignes.Count > ModificationArticle.LignesDescription || lignes.Any(l => l.Length > ModificationArticle.LargeurDescription)))
                throw new RegleMetierException($"La description {libelle} ne peut dépasser {ModificationArticle.LignesDescription} lignes de {ModificationArticle.LargeurDescription} caractères.");
        }
    }

    // Contrôles des zones des onglets « Fiche article » et « Conditionnement » (tailles, listes fixes, ancien article)
    internal static void ControlerZones(ModificationArticle m, Func<string, bool> change)
    {
        foreach (var (colonne, valeur) in ArticlesDb2.ZonesModifiables)
        {
            if (!change(colonne)) continue;
            if (ArticlesDb2.Nombres.TryGetValue(colonne, out var n) && valeur(m) is decimal d)
            {
                var max = 1m; for (var i = 0; i < n.Entiers; i++) max *= 10;
                if (d < 0) throw new RegleMetierException($"{n.Libelle} ne peut pas être négatif.");
                if (d >= max || decimal.Round(d, n.Decimales) != d)
                    throw new RegleMetierException($"{n.Libelle} doit être inférieur à {max:N0}" + (n.Decimales > 0 ? $" avec {n.Decimales} décimale(s) au plus." : ", sans décimale."));
            }
            if (ArticlesDb2.Textes.TryGetValue(colonne, out var t) && valeur(m) is string s && s.Length > t.Longueur)
                throw new RegleMetierException($"{t.Libelle} ne peut dépasser {t.Longueur} caractères.");
        }
        if (change("ATYEMB") && m.UniteConditionnement != "" && ListesSaisieArticle.UnitesConditionnement.All(u => u.Code != m.UniteConditionnement))
            throw new RegleMetierException("L'unité de conditionnement n'existe pas.");
        if (change("AOPT2") && m.ExpressionTranches != "" && ListesSaisieArticle.ExpressionsTranches.All(u => u.Code != m.ExpressionTranches))
            throw new RegleMetierException("L'expression des tranches de quantité doit être « Exemplaire » ou « Conditionnement ».");
        if (change("APPLAN") && !ListesSaisieArticle.PlansPalettisation.Contains(m.PlanPalettisation))
            throw new RegleMetierException("Le code plan de palettisation n'existe pas.");
        if (change("ACODHT") && ListesSaisieArticle.UnitesFormat.All(u => u.Code != m.UniteFormat))
            throw new RegleMetierException("L'unité du format doit être les millimètres ou les pouces.");
        if ((change("AANCART") || change("AANCIND")) && m.AncienArticle == "" && m.AncienIndice != "")
            throw new RegleMetierException("L'indice de l'ancien article ne doit pas être renseigné sans l'article.");
        if (change("AGESTU") && ListesSaisieArticle.GestionsUnite.All(g => g.Code != m.GestionUnite))
            throw new RegleMetierException("La gestion par unité doit être « Aucune », « SSCC - BL auto » ou « Palette - BL manuel ».");
        // Prévision (SPF012 LPNMOI 2 chiffres, LPMFAB 8 chiffres), valeurs d'étiquette (SPF015, 30 caractères)
        foreach (var (valeur, chiffres, libelle) in new[] { (m.MoisPrevision, 2, "Le nombre de mois de prévision"), (m.MiniFabrication, 8, "Le mini de fabrication") })
        {
            var max = 1m; for (var i = 0; i < chiffres; i++) max *= 10;
            if (valeur < 0 || valeur >= max || decimal.Round(valeur, 0) != valeur)
                throw new RegleMetierException($"{libelle} doit être un entier positif inférieur à {max:N0}.");
        }
        if (m.ValeursEtiquette.Length != 5 || m.ValeursEtiquette.Any(v => v.Length > 30))
            throw new RegleMetierException("Une valeur de champ d'étiquette ne peut dépasser 30 caractères.");
    }

    internal static CriteresRechercheArticles Normaliser(CriteresRechercheArticles criteres)
    {
        var c = criteres.Copier();
        static string Code(string x) => x.Trim().ToUpperInvariant();
        // « * » seul (ou « ** ») n'est pas un critère
        static string Debut(string x) => Code(x).Trim('*') == "" ? "" : Code(x);
        (c.Article, c.ReferenceImprimee, c.Designation) = (Debut(c.Article), Debut(c.ReferenceImprimee), c.Designation.Trim());
        (c.Famille, c.SousFamille, c.CodeStat1, c.CodeStat2, c.CodeStat3) =
            (Code(c.Famille), Code(c.SousFamille), Code(c.CodeStat1), Code(c.CodeStat2), Code(c.CodeStat3));
        (c.Ean, c.NumeroBox, c.Marche, c.Norme, c.Approvisionneur, c.CodeOnglet, c.Fabricant) =
            (c.Ean.Trim(), Code(c.NumeroBox), c.Marche.Trim(), Code(c.Norme), Code(c.Approvisionneur), Code(c.CodeOnglet), Code(c.Fabricant));
        (c.CleCommande, c.CleOf) = (Code(c.CleCommande), Code(c.CleOf));
        c.Classements = [.. c.Classements.Select(Code)];
        return c;
    }

    // Controle de FEN_GestionArticles : au moins un critère (R1), commande ou OF (R2), sous-famille avec sa famille.
    // Les cases (remplacés, clôturés, non gérés) et le type ne suffisent pas.
    internal static void Controler(CriteresRechercheArticles c)
    {
        var aucun = c.Article == "" && c.ReferenceImprimee == "" && !ArticlesDb2.MotsDesignation(c.Designation).Any() && c.CompteClient is null or 0
            && c.Famille == "" && c.SousFamille == "" && c.CodeStat1 == "" && c.CodeStat2 == "" && c.CodeStat3 == ""
            && c.LargeurFini is null or 0 && c.HauteurFini is null or 0 && c.TroisiemeCote is null or 0 && c.LargeurOuvert is null or 0
            && c.HauteurOuvert is null or 0 && c.Produit is null or 0 && c.Ean == "" && c.NumeroBox == "" && c.Marche == ""
            && c.Norme == "" && c.Classements.All(x => x == "") && c.Approvisionneur == "" && c.CodeOnglet == "" && c.Fabricant == ""
            && c.Process is null or 0 && c.Commande is null or 0 && c.Of is null or 0 && c.SansCommandeNiOfDepuis is null;
        if (aucun) throw new RegleMetierException("Au moins un critère de recherche doit être renseigné.");
        if (c.Commande is > 0 && c.Of is > 0)
            throw new RegleMetierException("Le n° de commande et le N° d'OF ne peuvent pas être renseignés en même temps.");
        if (c.SousFamille != "" && c.Famille == "") throw new RegleMetierException("La famille doit être renseignée.");
        if (c.CompteClient is > 0 && c.CompteGeneral is null or 0) throw new RegleMetierException("Le compte général du client doit être renseigné.");
    }
}

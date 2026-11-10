using System.Data;
using System.Data.Odbc;
using NetPrint.Socle.Donnees;

namespace NetPrint.Noyau.Articles;

// =====================================================================
// Écritures SPF010 (FEN_SaisieArticle, FEN_GestionArticles) : modification des zones des onglets, clôture et réactivation.
// La modification écrit SPF010, la prévision (SPF012) et les valeurs d'étiquette (SPF015) dans une transaction (le WinDev
// les écrit l'une après l'autre) ; elle ne s'applique que si les valeurs lues à l'ouverture n'ont pas changé (conditions dans
// le WHERE : pas de fenêtre entre relecture et écriture).
// =====================================================================
internal sealed partial class ArticlesDb2
{
    // Zones modifiables, dans l'ordre : colonne SPF010 et valeur tirée de la saisie
    internal static IReadOnlyList<(string Colonne, Func<ModificationArticle, object?> Valeur)> ZonesModifiables { get; } = Zones();

    private static List<(string, Func<ModificationArticle, object?>)> Zones()
    {
        var zones = new List<(string, Func<ModificationArticle, object?>)>
        {
            ("ADES", m => m.Designation), ("ARFIMP", m => m.ReferenceImprimee), ("ARFCOL", m => m.ReferenceColorimetrie),
            ("AUNITE", m => m.Unite), ("APVENT", m => m.PrixVente), ("APRVT", m => m.PrixRevient),
            // Date du prix de revient : réécrite seulement si elle a été changée (une date invalide en base reste telle quelle)
            ("ADPRAA", m => DatePrix(m, d => d.Year, "ADPRAA")), ("ADPRMM", m => DatePrix(m, d => d.Month, "ADPRMM")),
            ("ADPRJJ", m => DatePrix(m, d => d.Day, "ADPRJJ")),
            ("ASTA1", m => m.CodeStat1), ("ASTA2", m => m.CodeStat2), ("ASTA3", m => m.CodeStat3),
            ("ACNORM", m => m.Norme), ("AEAN", m => m.Ean), ("AAUTCA", m => m.AutreCode), ("AHSCODE", m => m.CodeDouanier),
            ("ANOMARC", m => m.Marche),
        };
        for (var i = 0; i < 5; i++) { var n = i; zones.Add(($"AFORM{n + 1}", m => m.Classements[n])); }
        // Revue du 09/11 : onglets « Fiche article » et « Conditionnement »
        zones.AddRange(
        [
            ("ALRFF", m => m.LargeurFini), ("AHAFF", m => m.HauteurFini), ("A3COTE", m => m.TroisiemeCote),
            ("ALRFO2", m => m.LargeurOuvert), ("AHAFO2", m => m.HauteurOuvert), ("ACODHT", m => m.UniteFormat), ("APDSEX", m => m.PoidsUnitaire),
            ("AOPT1", m => Case(m, m.EditerSurBl, "AOPT1")), ("AFRACC", m => Case(m, m.FractionnableCommande, "AFRACC")),
            ("AFRACL", m => Case(m, m.FractionnableLivraison, "AFRACL")), ("ACABBL", m => Case(m, m.CodeBarreBl, "ACABBL")),
            ("ANFICO", m => m.FicheComposition), ("AMODEL", m => m.Produit), ("APROC", m => m.Process),
            ("AANCART", m => m.AncienArticle), ("AANCIND", m => m.AncienIndice),
            ("AAPPTP", m => Case(m, m.AppliquerTarifProduit, "AAPPTP")), ("AOPT8", m => Case(m, m.ContratEnQuantite, "AOPT8")),
            ("AOPT2", m => m.ExpressionTranches), ("AOPT6", m => Case(m, m.FabriqueExterieur, "AOPT6")), ("ANBOX", m => m.NumeroBox),
            ("ARECTOS", m => Case(m, m.RectoSeul, "ARECTOS")), ("ANATST", m => m.SousTraitance), ("ANBDLU", m => m.MoisDlu),
            ("ACPACH", m => m.CompteAchat), ("ACPVTE", m => m.CompteVente), ("AOPT7", m => Case(m, m.FraisDePort, "AOPT7")),
            ("AEMBP", m => m.EmballagePar), ("ATYEMB", m => m.UniteConditionnement), ("AMATUC", m => m.MatiereUc),
            ("AMATUC2", m => m.MatiereUc2), ("APDSU", m => m.PoidsUc), ("ANCAR", m => m.UcParCarton), ("ACSRANG", m => m.Rangees),
            ("ACSHAUT", m => m.Hauteurs), ("AMATBA", m => m.MatiereBarquette),
            ("AUCOBS", m => m.ObservationsConditionnement[0]), ("AUCOBS2", m => m.ObservationsConditionnement[1]),
            ("AUCOBS3", m => m.ObservationsConditionnement[2]),
            ("ACSPARA", m => m.RangeesParalleles), ("ACSCLOI", m => m.Cloisons), ("ACLOIOBS", m => m.ObservationCloisons),
            ("ACSINTE", m => m.Intercalaires), ("AINTEOBS", m => m.ObservationIntercalaires), ("ACALAGE", m => m.Calage),
            ("AMATPA", m => m.MatierePalette), ("ANPAL", m => m.UcParPalette), ("APCOUCHE", m => m.Couches),
            ("APCSPCOU", m => m.CaissesParCouche), ("APPLAN", m => m.PlanPalettisation),
            ("APALOBS", m => m.ObservationsPalette[0]), ("APALOBS2", m => m.ObservationsPalette[1]), ("APALOBS3", m => m.ObservationsPalette[2]),
            ("AHAMAXP", m => m.HauteurMaxi), ("APDMAXP", m => m.PoidsMaxi),
            ("ACONDP", m => Case(m, m.ConditionnementSelonProduit, "ACONDP")), ("AOPT3", m => Case(m, m.QuantitesEnUc, "AOPT3")),
            ("AREMCON1", m => m.RemarquesConditionnement[0]), ("AREMCON2", m => m.RemarquesConditionnement[1]),
            // Onglets « Qualité », « Appro/Stock », « Navigateur », « Étiquettes » et « BAG »
            ("AEVSP", m => Case(m, m.EnvoiSystematiquePv, "AEVSP")), ("ANFSPC", m => m.FicheSpecClient),
            ("AEFSPC", m => DateZone(m, m.FicheSpecClientRecue, "AEFSPC")), ("ARFSPC", m => DateZone(m, m.FicheSpecClientValidee, "ARFSPC")),
            ("AEFSPI", m => DateZone(m, m.FicheSpecInterneEnvoyee, "AEFSPI")), ("ARFSPI", m => DateZone(m, m.FicheSpecInterneValidee, "ARFSPI")),
            ("AOFSPI", m => m.ObservationSpecInterne), ("AOPT5", m => Case(m, m.DelegationPrelevement, "AOPT5")),
            ("AQTREA", m => m.StockAlerte), ("AAPPRO", m => m.Reappro), ("AMINIL", m => m.MiniLivraison), ("ACEMPL", m => m.Emplacement),
            ("AOPT4", m => Case(m, m.ControleDisponibleNegatif, "AOPT4")), ("AGESTU", m => m.GestionUnite),
            ("AIGGRI", m => Case(m, m.IgnorerGrilles, "AIGGRI")), ("AFOPT1", m => Case(m, m.IgnorerPagesWeb, "AFOPT1")),
            ("AINIAP", m => m.InitialesApprovisionneur), ("ARFONG", m => m.OngletNavigateur), ("ARFCLA", m => m.ReferenceClassement),
            ("ALBCLA", m => m.LibelleClassement), ("AMODLE", m => m.ModeleEtiquette),
            ("AOBSBAG1", m => m.ObservationsBag[0]), ("AOBSBAG2", m => m.ObservationsBag[1]),
        ]);
        for (var i = 0; i < ModificationArticle.LignesDescription; i++)
        {
            var n = i;
            zones.Add((ColonnesCommerciales[n], m => Ligne(m.DescriptionCommerciale, n)));
            zones.Add((ColonnesTechniques[n], m => Ligne(m.DescriptionTechnique, n)));
        }
        return zones;
    }

    // Zone numérique de SPF010 parmi les zones modifiables
    internal static bool EstNumerique(string colonne) =>
        Nombres.ContainsKey(colonne) || Dates.Contains(colonne) || colonne is "APVENT" or "APRVT" || colonne.StartsWith("ADPR");

    // Dates AAAAMMJJ de la fiche de spécification (0 : pas de date)
    private static readonly HashSet<string> Dates = ["AEFSPC", "ARFSPC", "AEFSPI", "ARFSPI"];

    // Date réécrite seulement si elle a été changée (une date invalide en base reste telle quelle)
    private static object? DateZone(ModificationArticle m, DateOnly? date, string colonne)
    {
        var origine = m.Origine.GetValueOrDefault(colonne);
        var lue = origine is null ? null : BaseDb2.DateAAAAMMJJ(Convert.ToInt32(origine));
        return date == lue ? origine : date is { } d ? BaseDb2.AAAAMMJJ(d) : 0;
    }

    // Case à cocher « O » / « N » : la valeur lue est gardée si la case n'a pas changé (un blanc n'est pas réécrit en « N »)
    private static string Case(ModificationArticle m, bool coche, string colonne)
    {
        var origine = Convert.ToString(m.Origine.GetValueOrDefault(colonne))?.Trim() ?? "";
        return coche == (origine == "O") ? origine : coche ? "O" : "N";
    }

    // Tailles des zones numériques (entiers, décimales) et longueurs des zones texte de SPF010, avec leur libellé
    internal static readonly Dictionary<string, (int Entiers, int Decimales, string Libelle)> Nombres = new()
    {
        ["ALRFF"] = (4, 2, "La largeur du format fini"), ["AHAFF"] = (4, 2, "La hauteur du format fini"), ["A3COTE"] = (4, 2, "La 3e cote"),
        ["ALRFO2"] = (4, 2, "La largeur du format ouvert"), ["AHAFO2"] = (4, 2, "La hauteur du format ouvert"), ["APDSEX"] = (5, 3, "Le poids unitaire"),
        ["ANFICO"] = (6, 0, "Le n° de fiche de composition"), ["AMODEL"] = (6, 0, "Le n° de produit"), ["APROC"] = (6, 0, "Le n° de process"),
        ["ANBDLU"] = (2, 0, "Le nombre de mois de DLU"), ["ACPACH"] = (6, 0, "Le compte d'achat"), ["ACPVTE"] = (6, 0, "Le compte de vente"),
        ["AEMBP"] = (8, 0, "L'emballage par"), ["AMATUC"] = (6, 0, "Le code matière 1"), ["AMATUC2"] = (6, 0, "Le code matière 2"),
        ["APDSU"] = (5, 2, "Le poids par UC"), ["ANCAR"] = (3, 0, "Le nombre d'UC par carton"), ["ACSRANG"] = (3, 0, "Le nombre de rangées"),
        ["ACSHAUT"] = (3, 0, "Le nombre de hauteurs"), ["AMATBA"] = (6, 0, "Le code matière barquette"), ["ACSPARA"] = (4, 0, "Les rangées parallèles"),
        ["ACSCLOI"] = (4, 0, "Le nombre de cloisons"), ["ACSINTE"] = (4, 0, "Le nombre d'intercalaires"), ["AMATPA"] = (6, 0, "Le code matière palette"),
        ["ANPAL"] = (3, 0, "Le nombre d'UC par palette"), ["APCOUCHE"] = (3, 0, "Le nombre de couches"), ["APCSPCOU"] = (3, 0, "Le nombre de caisses par couche"),
        ["AHAMAXP"] = (1, 1, "La hauteur maxi"), ["APDMAXP"] = (4, 0, "Le poids maxi"),
        ["AQTREA"] = (9, 0, "Le stock alerte"), ["AAPPRO"] = (9, 0, "Le réapprovisionnement"), ["AMINIL"] = (9, 0, "Le minimum de livraison"),
    };

    internal static readonly Dictionary<string, (int Longueur, string Libelle)> Textes = new()
    {
        ["AANCART"] = (15, "L'ancien article"), ["AANCIND"] = (2, "L'indice de l'ancien article"), ["ANBOX"] = (15, "Le n° de box"),
        ["ANATST"] = (2, "La nature de sous-traitance"), ["AUCOBS"] = (30, "Une observation de conditionnement"),
        ["AUCOBS2"] = (30, "Une observation de conditionnement"), ["AUCOBS3"] = (30, "Une observation de conditionnement"),
        ["ACLOIOBS"] = (30, "L'observation des cloisons"), ["AINTEOBS"] = (30, "L'observation des intercalaires"), ["ACALAGE"] = (30, "Le calage"),
        ["APALOBS"] = (30, "Une observation de palette"), ["APALOBS2"] = (30, "Une observation de palette"), ["APALOBS3"] = (30, "Une observation de palette"),
        ["AREMCON1"] = (40, "Une remarque de conditionnement"), ["AREMCON2"] = (40, "Une remarque de conditionnement"),
        ["ANFSPC"] = (20, "Le n° de fiche de spécification client"), ["AOFSPI"] = (20, "L'observation de la fiche de spécification interne"),
        ["ACEMPL"] = (8, "L'emplacement"), ["AINIAP"] = (3, "Les initiales de l'approvisionneur"), ["ARFONG"] = (3, "L'onglet navigateur"),
        ["ARFCLA"] = (20, "La référence de classement"), ["ALBCLA"] = (40, "Le libellé de classement"), ["AMODLE"] = (25, "Le modèle d'étiquette"),
        ["AOBSBAG1"] = (40, "Une observation BAG"), ["AOBSBAG2"] = (40, "Une observation BAG"),
    };

    private static object? DatePrix(ModificationArticle m, Func<DateOnly, int> partie, string colonne) =>
        m.DatePrixRevient == m.DatePrixRevientLue ? m.Origine.GetValueOrDefault(colonne) : m.DatePrixRevient is { } d ? partie(d) : 0;

    // Codes, comparés sans tenir compte de la casse (la saisie est mise en majuscules) ; les textes libres gardent leur casse
    private static readonly HashSet<string> Codes =
        ["AUNITE", "ASTA1", "ASTA2", "ASTA3", "ACNORM", "ACODHT", "AANCART", "AANCIND", "AOPT2", "ANBOX", "ANATST", "ATYEMB", "APPLAN", "AGESTU", "AINIAP", "ARFONG"];

    // Zones dont la saisie diffère de la valeur lue (aux espaces de bord près ; à la casse près pour un code : la normalisation
    // d'une zone non touchée ne la réécrit pas)
    internal static List<(string Colonne, object? Valeur)> ZonesModifiees(ModificationArticle m)
    {
        var modifiees = new List<(string, object?)>();
        foreach (var (colonne, valeur) in ZonesModifiables)
        {
            var nouvelle = valeur(m);
            var origine = m.Origine.GetValueOrDefault(colonne);
            var identique = (nouvelle, origine) switch
            {
                (string n, string o) => n == o.Trim() || Codes.Contains(colonne) && n == o.Trim().ToUpperInvariant(),
                (string n, null) => n == "",
                (null, null) => true,
                (_, null) => Convert.ToDecimal(nouvelle) == 0,
                _ => Convert.ToDecimal(nouvelle) == Convert.ToDecimal(origine),
            };
            if (!identique) modifiees.Add((colonne, nouvelle));
        }
        return modifiees;
    }

    private static string Ligne(string texte, int n) => ModificationArticle.Lignes(texte) is var l && n < l.Count ? l[n].TrimEnd() : "";

    // Saisie initialisée avec les valeurs en base ; null si l'article n'existe pas
    public async Task<ModificationArticle?> PreparerModificationAsync(int societe, string article, string indice, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx,
            $"SELECT {string.Join(", ", ZonesModifiables.Select(z => z.Colonne))}, AGEN, ACLI, APROOFS FROM {Bib}.SPF010 " +
            "WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?",
            [societe, article, indice]);
        var origine = new Dictionary<string, object?>();
        int gen, cli;
        string lien;
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await rd.ReadAsync(ct)) return null;
            var n = ZonesModifiables.Count;
            for (var i = 0; i < n; i++)
                origine[ZonesModifiables[i].Colonne] = rd.IsDBNull(i) ? null : rd.GetValue(i) is string s ? s.TrimEnd() : rd.GetValue(i);
            (gen, cli, lien) = (rd.Entier(n), rd.Entier(n + 1), rd.Texte(n + 2));
        }
        var bloque = await SurPreBlAsync(cnx, societe, article, indice, ct);
        var prevision = await PrevisionAsync(cnx, null, societe, gen, cli, article, ct);
        var etiquette = await ValeursEtiquetteAsync(cnx, null, societe, article, indice, ct);
        string T(string c) => Convert.ToString(origine[c])?.Trim() ?? "";
        decimal N(string c) => origine[c] is null ? 0 : Convert.ToDecimal(origine[c]);
        DateOnly? Date(string c) => BaseDb2.DateAAAAMMJJ((int)N(c));
        var champs = await ChampsEtiquetteAsync(cnx, societe, T("AMODLE"), gen, cli, ct);
        string Texte(string[] colonnes) => string.Join('\n', TexteSansFin([.. colonnes.Select(c => Convert.ToString(origine[c]) ?? "")]));
        var datePrix = BaseDb2.Date((int)N("ADPRAA"), (int)N("ADPRMM"), (int)N("ADPRJJ"));
        return new ModificationArticle
        {
            Article = article, Indice = indice, Origine = origine, DatePrixRevientLue = datePrix,
            Designation = T("ADES"), ReferenceImprimee = T("ARFIMP"), ReferenceColorimetrie = T("ARFCOL"), Unite = T("AUNITE"),
            PrixVente = N("APVENT"), PrixRevient = N("APRVT"),
            DatePrixRevient = datePrix,
            CodeStat1 = T("ASTA1"), CodeStat2 = T("ASTA2"), CodeStat3 = T("ASTA3"),
            Classements = [.. Enumerable.Range(1, 5).Select(i => T($"AFORM{i}"))],
            Norme = T("ACNORM"), Ean = T("AEAN"), AutreCode = T("AAUTCA"), CodeDouanier = T("AHSCODE"), Marche = T("ANOMARC"),
            DescriptionCommerciale = Texte(ColonnesCommerciales), DescriptionTechnique = Texte(ColonnesTechniques),
            LargeurFini = N("ALRFF"), HauteurFini = N("AHAFF"), TroisiemeCote = N("A3COTE"), LargeurOuvert = N("ALRFO2"),
            HauteurOuvert = N("AHAFO2"), UniteFormat = T("ACODHT"), PoidsUnitaire = N("APDSEX"),
            EditerSurBl = T("AOPT1") == "O", FractionnableCommande = T("AFRACC") == "O", FractionnableLivraison = T("AFRACL") == "O",
            CodeBarreBl = T("ACABBL") == "O", FicheComposition = N("ANFICO"), Produit = N("AMODEL"), Process = N("APROC"),
            AncienArticle = T("AANCART"), AncienIndice = T("AANCIND"), AppliquerTarifProduit = T("AAPPTP") == "O",
            ContratEnQuantite = T("AOPT8") == "O", ExpressionTranches = T("AOPT2"), FabriqueExterieur = T("AOPT6") == "O",
            NumeroBox = T("ANBOX"), RectoSeul = T("ARECTOS") == "O", SousTraitance = T("ANATST"), MoisDlu = N("ANBDLU"),
            CompteAchat = N("ACPACH"), CompteVente = N("ACPVTE"), FraisDePort = T("AOPT7") == "O",
            EmballagePar = N("AEMBP"), UniteConditionnement = T("ATYEMB"), MatiereUc = N("AMATUC"), MatiereUc2 = N("AMATUC2"),
            PoidsUc = N("APDSU"), UcParCarton = N("ANCAR"), Rangees = N("ACSRANG"), Hauteurs = N("ACSHAUT"), MatiereBarquette = N("AMATBA"),
            ObservationsConditionnement = [T("AUCOBS"), T("AUCOBS2"), T("AUCOBS3")], RangeesParalleles = N("ACSPARA"), Cloisons = N("ACSCLOI"),
            ObservationCloisons = T("ACLOIOBS"), Intercalaires = N("ACSINTE"), ObservationIntercalaires = T("AINTEOBS"), Calage = T("ACALAGE"),
            MatierePalette = N("AMATPA"), UcParPalette = N("ANPAL"), Couches = N("APCOUCHE"), CaissesParCouche = N("APCSPCOU"),
            PlanPalettisation = T("APPLAN"), ObservationsPalette = [T("APALOBS"), T("APALOBS2"), T("APALOBS3")],
            HauteurMaxi = N("AHAMAXP"), PoidsMaxi = N("APDMAXP"), ConditionnementSelonProduit = T("ACONDP") == "O", QuantitesEnUc = T("AOPT3") == "O",
            RemarquesConditionnement = [T("AREMCON1"), T("AREMCON2")], EmballageBloque = bloque,
            EnvoiSystematiquePv = T("AEVSP") == "O", FicheSpecClient = T("ANFSPC"), FicheSpecClientRecue = Date("AEFSPC"),
            FicheSpecClientValidee = Date("ARFSPC"), FicheSpecInterneEnvoyee = Date("AEFSPI"), FicheSpecInterneValidee = Date("ARFSPI"),
            ObservationSpecInterne = T("AOFSPI"), DelegationPrelevement = T("AOPT5") == "O",
            StockAlerte = N("AQTREA"), Reappro = N("AAPPRO"), MiniLivraison = N("AMINIL"), Emplacement = T("ACEMPL"),
            ControleDisponibleNegatif = T("AOPT4") == "O", GestionUnite = T("AGESTU"), IgnorerGrilles = T("AIGGRI") == "O",
            IgnorerPagesWeb = T("AFOPT1") == "O", MoisPrevision = prevision?.Mois ?? 0, MiniFabrication = prevision?.Mini ?? 0, PrevisionLue = prevision,
            InitialesApprovisionneur = T("AINIAP"), OngletNavigateur = T("ARFONG"), ReferenceClassement = T("ARFCLA"), LibelleClassement = T("ALBCLA"),
            ModeleEtiquette = T("AMODLE"), ChampsEtiquette = champs, ValeursEtiquetteLues = etiquette,
            ValeursEtiquette = ModificationArticle.ValeursAffichees(champs, etiquette),
            ObservationsBag = [T("AOBSBAG1"), T("AOBSBAG2")], LienProofscope = lien, CompteGeneral = gen, CompteClient = cli,
        };
    }

    // Prévision de l'article pour son client (SPF012 type 5, sans code stat ni produit), comme FEN_SaisieArticle
    private const string ClePrevision = "RSOC = ? AND LPGEN = ? AND LPCLI = ? AND LPTYPE = '5' AND LPSTAT = ' ' AND LPPROD = 0 AND LPART = ?";

    private async Task<(decimal Mois, decimal Mini)?> PrevisionAsync(OdbcConnection cnx, OdbcTransaction? tx, int societe, int gen, int cli,
        string article, CancellationToken ct)
    {
        await using var cmd = Commande(cnx, tx, $"SELECT LPNMOI, LPMFAB FROM {Bib}.SPF012 WHERE {ClePrevision} FETCH FIRST 1 ROW ONLY",
            [societe, gen, cli, article]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        return await rd.ReadAsync(ct) ? (rd.Nombre(0), rd.Nombre(1)) : null;
    }

    // Valeurs propres à l'article des champs de son modèle d'étiquette (SPF015) ; null : aucune ligne
    private async Task<IReadOnlyList<string>?> ValeursEtiquetteAsync(OdbcConnection cnx, OdbcTransaction? tx, int societe, string article,
        string indice, CancellationToken ct)
    {
        await using var cmd = Commande(cnx, tx,
            $"SELECT AEVAL1, AEVAL2, AEVAL3, AEVAL4, AEVAL5 FROM {Bib}.SPF015 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ? FETCH FIRST 1 ROW ONLY",
            [societe, article, indice]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        // Blancs de fin seulement : la valeur relue dans la transaction doit être identique à celle lue à l'ouverture
        return await rd.ReadAsync(ct) ? [.. Enumerable.Range(0, 5).Select(i => rd.IsDBNull(i) ? "" : Convert.ToString(rd.GetValue(i))!.TrimEnd())] : null;
    }

    public async Task<IReadOnlyList<ChampEtiquette>> ChampsEtiquetteAsync(int societe, string modele, int gen, int cli, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await ChampsEtiquetteAsync(cnx, societe, modele, gen, cli, ct);
    }

    // Champs du modèle d'étiquette (ETI010) : modèle propre au client, sinon modèle commun (client 0) ; aucun si le modèle n'existe pas
    private async Task<IReadOnlyList<ChampEtiquette>> ChampsEtiquetteAsync(OdbcConnection cnx, int societe, string modele, int gen, int cli,
        CancellationToken ct)
    {
        if (modele == "") return [];
        await using var cmd = Commande(cnx,
            $"SELECT EMCHA1, EMCHA2, EMCHA3, EMCHA4, EMCHA5, EMVDC1, EMVDC2, EMVDC3, EMVDC4, EMVDC5 FROM {Bib}.ETI010 " +
            "WHERE RSOC = ? AND EMMODL = ? AND (EMGEN = ? AND EMCLI = ? OR EMGEN = 0 AND EMCLI = 0) " +
            "ORDER BY CASE WHEN EMGEN = 0 AND EMCLI = 0 THEN 1 ELSE 0 END FETCH FIRST 1 ROW ONLY", [societe, modele, gen, cli]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        return await rd.ReadAsync(ct) ? [.. Enumerable.Range(0, 5).Select(i => new ChampEtiquette(rd.Texte(i), rd.Texte(i + 5)))] : [];
    }

    public async Task<bool> SurPreBlAsync(int societe, string article, string indice, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        return await SurPreBlAsync(cnx, societe, article, indice, ct);
    }

    // Article sur un pré-BL non terminé (comme FEN_SaisieArticle : EXP510 dont l'en-tête EXP509 n'a pas HENBL = 'O')
    private async Task<bool> SurPreBlAsync(OdbcConnection cnx, int societe, string article, string indice, CancellationToken ct)
    {
        await using var cmd = Commande(cnx,
            $"SELECT COUNT(*) FROM {Bib}.EXP510 d WHERE d.RSOC = ? AND d.DART = ? AND d.DIND = ? " +
            $"AND EXISTS (SELECT 1 FROM {Bib}.EXP509 e WHERE e.RSOC = d.RSOC AND e.HNOBL = d.HNOBL AND e.HENBL <> 'O')",
            [societe, article, indice]);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct)) > 0;
    }

    // Listes de la saisie : unités de vente (AA00083 'UV' comme FEN_SaisieArticle) et codes douaniers (DDVLLSP liste 116 ; la
    // colonne du n° de liste, « ààCND », est lue par sa position : son nom ne passe pas par ODBC)
    private const int ListeCodesDouaniers = 116;

    public async Task<ListesSaisieArticle> ListesSaisieAsync(int societe, CancellationToken ct)
    {
        var unites = new List<string>();
        var douane = new List<CodeLibelleArticle>();
        await using var cnx = await OuvrirAsync(ct);
        await using (var cmd = Commande(cnx,
            $"SELECT RARG FROM {Bib}.AA00083 WHERE RSOC = ? AND RTABLE = 'UV' AND TTAG <> '*' AND RARG <> '.' AND RARG <> '..' " +
            "AND TNUM <> 999999999 ORDER BY RARG", [societe]))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct)) unites.Add(rd.Texte(0));
        await using (var cmd = Commande(cnx, $"SELECT * FROM {Bib}.DDVLLSP WHERE CNDTYP = 'VAL' AND INTVAL <> ''", []))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                if (Convert.ToInt32(rd.GetValue(0)) == ListeCodesDouaniers)
                    douane.Add(new(Convert.ToString(rd["INTVAL"])?.Trim() ?? "", Convert.ToString(rd["CNDTXT"])?.Trim() ?? ""));
        return new ListesSaisieArticle(unites, [.. douane.OrderBy(d => d.Code)]);
    }

    // Seules les zones modifiées sont écrites, avec la prévision (SPF012) et les valeurs d'étiquette (SPF015) si elles ont changé ;
    // false : l'article a été modifié par un autre poste depuis l'ouverture (ou n'existe plus), rien n'est écrit
    public async Task<bool> ModifierAsync(int societe, ModificationArticle m, IReadOnlyList<(string Colonne, object? Valeur)> modifiees,
        AnnexesModifiees annexes, CancellationToken ct)
    {
        if (ZonesModifiables.Any(z => !m.Origine.ContainsKey(z.Colonne)))
            throw new InvalidOperationException("La saisie doit venir de PreparerModificationAsync (valeurs d'origine absentes).");
        if (modifiees.Count == 0 && !annexes.Prevision && !annexes.Etiquette) return true;
        await using var cnx = await OuvrirAsync(ct);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var fait = (modifiees.Count == 0 || await ModifierSpf010Async(cnx, tx, societe, m, modifiees, ct))
                   && (!annexes.Prevision || await EcrirePrevisionAsync(cnx, tx, societe, m, ct))
                   && (!annexes.Etiquette || await EcrireEtiquetteAsync(cnx, tx, societe, m, annexes.ValeursEtiquette, ct));
        if (fait) await tx.CommitAsync(ct);
        else await tx.RollbackAsync(ct);
        return fait;
    }

    private async Task<bool> ModifierSpf010Async(OdbcConnection cnx, OdbcTransaction tx, int societe, ModificationArticle m,
        IReadOnlyList<(string Colonne, object? Valeur)> modifiees, CancellationToken ct)
    {
        var valeurs = new List<object?>();
        var set = new List<string>();
        foreach (var (colonne, valeur) in modifiees) { set.Add($"{colonne} = ?"); valeurs.Add(valeur); }
        valeurs.AddRange([societe, m.Article, m.Indice]);
        // Verrou optimiste : chaque zone a encore sa valeur d'origine (une zone nulle à l'origine doit l'être restée)
        var where = new List<string>();
        foreach (var (colonne, _) in ZonesModifiables)
        {
            if (m.Origine.GetValueOrDefault(colonne) is { } v) { where.Add($"{colonne} = ?"); valeurs.Add(v); }
            else where.Add($"{colonne} IS NULL");
        }
        await using var cmd = Commande(cnx, tx,
            $"UPDATE {Bib}.SPF010 SET {string.Join(", ", set)} WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ? AND {string.Join(" AND ", where)}",
            [.. valeurs]);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    // Ligne SPF012 mise à jour, supprimée (mois et mini à 0) ou créée ; false si elle n'a plus les valeurs lues à l'ouverture
    private async Task<bool> EcrirePrevisionAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, ModificationArticle m, CancellationToken ct)
    {
        object?[] cle = [societe, m.CompteGeneral, m.CompteClient, m.Article];
        var vide = m.MoisPrevision == 0 && m.MiniFabrication == 0;
        if (m.PrevisionLue is { } lue)
        {
            await using var cmd = vide
                ? Commande(cnx, tx, $"DELETE FROM {Bib}.SPF012 WHERE {ClePrevision} AND LPNMOI = ? AND LPMFAB = ?", [.. cle, lue.Mois, lue.Mini])
                : Commande(cnx, tx, $"UPDATE {Bib}.SPF012 SET LPNMOI = ?, LPMFAB = ? WHERE {ClePrevision} AND LPNMOI = ? AND LPMFAB = ?",
                    [m.MoisPrevision, m.MiniFabrication, .. cle, lue.Mois, lue.Mini]);
            return await cmd.ExecuteNonQueryAsync(ct) > 0;
        }
        // Aucune ligne à l'ouverture : il ne doit pas en être apparu une depuis
        if (await PrevisionAsync(cnx, tx, societe, m.CompteGeneral, m.CompteClient, m.Article, ct) is not null) return false;
        if (vide) return true;
        await using var insert = Commande(cnx, tx,
            $"INSERT INTO {Bib}.SPF012 (RSOC, LPGEN, LPCLI, LPTYPE, LPSTAT, LPNMOI, LPMFAB, LPPROD, LPART, LPNSEM) VALUES (?, ?, ?, '5', ' ', ?, ?, 0, ?, 0)",
            [societe, m.CompteGeneral, m.CompteClient, m.MoisPrevision, m.MiniFabrication, m.Article]);
        return await insert.ExecuteNonQueryAsync(ct) == 1;
    }

    // Ligne SPF015 remplacée (lignes de l'article supprimées comme le WinDev, puis recréée si une valeur diffère du modèle) ;
    // false si elle n'a plus les valeurs lues à l'ouverture, ou si le modèle d'étiquette de l'article a changé entre-temps
    private async Task<bool> EcrireEtiquetteAsync(OdbcConnection cnx, OdbcTransaction tx, int societe, ModificationArticle m,
        IReadOnlyList<string>? valeurs, CancellationToken ct)
    {
        object?[] cle = [societe, m.Article, m.Indice];
        await using (var modele = Commande(cnx, tx, $"SELECT AMODLE FROM {Bib}.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?", cle))
            // Modèle en base (déjà mis à jour dans la transaction s'il a changé) : celui des valeurs écrites
            if ((Convert.ToString(await modele.ExecuteScalarAsync(ct)) ?? "").Trim() != m.ModeleEtiquette) return false;
        var actuelles = await ValeursEtiquetteAsync(cnx, tx, societe, m.Article, m.Indice, ct);
        if (!(actuelles ?? []).SequenceEqual(m.ValeursEtiquetteLues ?? [])) return false;
        if (actuelles is not null)
        {
            await using var cmd = Commande(cnx, tx, $"DELETE FROM {Bib}.SPF015 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?", cle);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        if (valeurs is null) return true;
        await using var insert = Commande(cnx, tx,
            $"INSERT INTO {Bib}.SPF015 (RSOC, AARTIC, AINDIC, AEVAL1, AEVAL2, AEVAL3, AEVAL4, AEVAL5) VALUES (?, ?, ?, ?, ?, ?, ?, ?)",
            [.. cle, .. valeurs]);
        return await insert.ExecuteNonQueryAsync(ct) == 1;
    }

    // R10 : stock, réservation ou quantité commandée sur un type de stock de nature N ou C (AK00F + AG00F), ou composant (SPFNOM)
    public async Task<(bool Stock, bool Composant)> EmpechementsClotureAsync(int societe, string article, string indice, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"""
            SELECT (SELECT COUNT(*) FROM {Bib}.AK00F K JOIN {Bib}.AG00F G ON G.RSOC = K.RSOC AND G.TSTSTO = K.PRTSTO AND G.TSPOUM IN ('N', 'C')
                    WHERE K.RSOC = ? AND K.PRREF = ? AND K.PRIND = ? AND (K.PRQENT > 0 OR K.PRQRES > 0 OR K.PRQCDE > 0)),
                   (SELECT COUNT(*) FROM {Bib}.SPFNOM N WHERE N.RSOC = ? AND N.ANCOMPA = ? AND N.ANCOMPI = ?)
            FROM SYSIBM.SYSDUMMY1
            """, [societe, article, indice, societe, article, indice]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        await rd.ReadAsync(ct);
        return (rd.Entier(0) > 0, rd.Entier(1) > 0);
    }

    // Passe le statut de « de » à « vers » ; false si l'article n'a pas (plus) le statut attendu
    public async Task<bool> ChangerStatutAsync(int societe, string article, string indice, string[] de, string vers, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx,
            $"UPDATE {Bib}.SPF010 SET AREMPL = ? WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ? AND AREMPL IN ({string.Join(", ", de.Select(_ => "?"))})",
            [vers, societe, article, indice, .. de]);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    // Codes inconnus parmi les zones modifiées : unité de vente (AA00083 'UV'), codes stat (AA00081 A1 à A3, non supprimés),
    // norme (NOR010F) ; un code déjà en base et non touché n'est pas recontrôlé
    public async Task<List<string>> CodesInconnusAsync(int societe, ModificationArticle m, ISet<string> modifiees, CancellationToken ct)
    {
        var b = Bib;
        var inconnus = new List<string>();
        await using var cnx = await OuvrirAsync(ct);
        async Task Verifier(string colonne, string valeur, string sql, string message, params object?[] valeurs)
        {
            if (valeur == "" || !modifiees.Contains(colonne)) return;
            await using var cmd = Commande(cnx, sql, valeurs);
            if (await cmd.ExecuteScalarAsync(ct) is null) inconnus.Add(message);
        }
        await Verifier("AUNITE", m.Unite, $"SELECT 1 FROM {b}.AA00083 WHERE RSOC = ? AND RTABLE = 'UV' AND RARG = ?",
            "L'unité de vente n'existe pas.", societe, m.Unite);
        foreach (var (colonne, code, table) in new[] { ("ASTA1", m.CodeStat1, "A1"), ("ASTA2", m.CodeStat2, "A2"), ("ASTA3", m.CodeStat3, "A3") })
            await Verifier(colonne, code, $"SELECT 1 FROM {b}.AA00081 WHERE RSOC = ? AND RTABLE = ? AND RARG = ? AND TTAG <> '*'",
                $"Le code statistique {code} n'existe pas.", societe, table, code);
        await Verifier("ACNORM", m.Norme, $"SELECT 1 FROM {b}.NOR010F WHERE RSOC = ? AND NOCOD = ? FETCH FIRST 1 ROW ONLY",
            "La norme n'existe pas.", societe, m.Norme);
        // Revue du 09/11 : contrôles de FEN_SaisieArticle sur les nouvelles zones
        foreach (var (colonne, matiere, libelle) in new[] { ("AMATUC", m.MatiereUc, "1"), ("AMATUC2", m.MatiereUc2, "2"),
                     ("AMATBA", m.MatiereBarquette, "barquette"), ("AMATPA", m.MatierePalette, "palette") })
            await Verifier(colonne, matiere == 0 ? "" : matiere.ToString("0"), $"SELECT 1 FROM {b}.C000F WHERE RSOC = ? AND RMATIE = ? AND GTAG <> '*'",
                $"Le code matière {libelle} ({matiere:0}) n'existe pas.", societe, matiere);
        await Verifier("APROC", m.Process == 0 ? "" : m.Process.ToString("0"), $"SELECT 1 FROM {b}.PRC100 WHERE RSOC = ? AND RPROCESS = ?",
            "Le process n'existe pas.", societe, m.Process);
        await Verifier("ANATST", m.SousTraitance, $"SELECT 1 FROM {b}.AA00081 WHERE RSOC = ? AND RTABLE = 'NS' AND RARG = ? AND TTAG <> '*'",
            "La nature de sous-traitance n'existe pas.", societe, m.SousTraitance);
        if (modifiees.Contains("AANCART") || modifiees.Contains("AANCIND"))
            await Verifier(modifiees.Contains("AANCART") ? "AANCART" : "AANCIND", m.AncienArticle, $"SELECT 1 FROM {b}.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?",
                "L'ancien article n'existe pas.", societe, m.AncienArticle, m.AncienIndice);
        await Verifier("ACEMPL", m.Emplacement, $"SELECT 1 FROM {b}.STO050 WHERE RSOC = ? AND ESEMP = ? FETCH FIRST 1 ROW ONLY",
            "L'emplacement n'existe pas.", societe, m.Emplacement);
        // Modèle du client de l'article ou modèle commun (ceux dont les champs sont proposés ; le WinDev acceptait celui d'un autre client)
        await Verifier("AMODLE", m.ModeleEtiquette,
            $"SELECT 1 FROM {b}.ETI010 WHERE RSOC = ? AND EMMODL = ? AND (EMGEN = ? AND EMCLI = ? OR EMGEN = 0 AND EMCLI = 0) FETCH FIRST 1 ROW ONLY",
            "Le modèle étiquette n'existe pas pour le client de l'article.", societe, m.ModeleEtiquette, m.CompteGeneral, m.CompteClient);
        if (modifiees.Contains("AHSCODE") && m.CodeDouanier != "")
        {
            var trouve = false;
            await using (var cmd = Commande(cnx, $"SELECT * FROM {b}.DDVLLSP WHERE CNDTYP = 'VAL' AND INTVAL = ?", [m.CodeDouanier]))
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
                while (!trouve && await rd.ReadAsync(ct)) trouve = Convert.ToInt32(rd.GetValue(0)) == ListeCodesDouaniers;
            if (!trouve) inconnus.Add("Le code douanier n'existe pas (liste 116).");
        }
        return inconnus;
    }

    // DOS006.PACONT = 'O' : codes utilisés comme noms de fichier ; PANOMP '1' article et indice, '2' référence imprimée (R5)
    public async Task<(bool Controle, string Zone)> NomsDeFichierAsync(int societe, CancellationToken ct)
    {
        await using var cnx = await OuvrirAsync(ct);
        await using var cmd = Commande(cnx, $"SELECT PACONT, PANOMP FROM {Bib}.DOS006 WHERE RSOC = ? FETCH FIRST 1 ROW ONLY", [societe]);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        return await rd.ReadAsync(ct) ? (rd.Texte(0) == "O", rd.Texte(1)) : (false, "");
    }

    // PRT000P1 du programme SPF010 pour le profil, sinon pour son groupe (AI00F) ; null : aucun paramétrage
    public async Task<IReadOnlyList<string>?> OptionsDroitsAsync(string profil, CancellationToken ct)
    {
        profil = profil.ToUpperInvariant();
        const string options = "AOPT01, AOPT02, AOPT03, AOPT04";
        await using var cnx = await OuvrirAsync(ct);
        static async Task<List<string>?> Lire(OdbcCommand cmd, CancellationToken ct)
        {
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            return await rd.ReadAsync(ct) ? [.. Enumerable.Range(0, 4).Select(rd.Texte)] : null;
        }
        await using (var cmd = Commande(cnx, $"SELECT {options} FROM {Bib}.PRT000P1 WHERE APGM = 'SPF010' AND AUSR = ? FETCH FIRST 1 ROW ONLY", [profil]))
            if (await Lire(cmd, ct) is { } u) return u;
        string groupe;
        await using (var cmd = Commande(cnx, $"SELECT AGROUP FROM {Bib}.AI00F WHERE RPRF = ? FETCH FIRST 1 ROW ONLY", [profil]))
            groupe = Convert.ToString(await cmd.ExecuteScalarAsync(ct))?.Trim() ?? "";
        if (groupe == "") return null;
        await using (var cmd = Commande(cnx, $"SELECT {options} FROM {Bib}.PRT000P1 WHERE APGM = 'SPF010' AND AGROUP = ? FETCH FIRST 1 ROW ONLY", [groupe]))
            return await Lire(cmd, ct);
    }
}

// Écritures hors SPF010 décidées par le service : prévision (SPF012), valeurs d'étiquette (SPF015 ; null : pas de ligne)
internal sealed record AnnexesModifiees(bool Prevision, bool Etiquette, IReadOnlyList<string>? ValeursEtiquette)
{
    public static readonly AnnexesModifiees Aucune = new(false, false, null);
}

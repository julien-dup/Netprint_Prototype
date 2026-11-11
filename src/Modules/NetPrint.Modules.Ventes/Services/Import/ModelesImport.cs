using System.Globalization;
using NetPrint.Modules.Ventes.Contrats;

namespace NetPrint.Modules.Ventes.Services.Import;

// =====================================================================
// Modèles d'import : colonnes du modèle (nom ↔ n°) pour la table NEGIMPM (zone IMCOLS « Article=4;Quantite=12 »),
// reprise des sections [TraitementN] d'un ImportCde.Ini du WinDev, contrôle du paramétrage (R1 de la fiche).
// =====================================================================
internal static class ModelesImportRegles
{
    // Nom en base, clé du .ini WinDev, lecture, écriture
    internal static readonly IReadOnlyList<(string Nom, string CleIni, Func<ColonnesImport, int> Lire, Func<ColonnesImport, int, ColonnesImport> Ecrire)> Colonnes =
    [
        ("Article", "ColArticle", c => c.Article, (c, v) => c with { Article = v }),
        ("Quantite", "ColQteCdee", c => c.Quantite, (c, v) => c with { Quantite = v }),
        ("DateLivraison", "ColDateLiv", c => c.DateLivraison, (c, v) => c with { DateLivraison = v }),
        ("Designation", "ColDesLigneCde", c => c.Designation, (c, v) => c with { Designation = v }),
        ("NumeroAppel", "ColNAppel", c => c.NumeroAppel, (c, v) => c with { NumeroAppel = v }),
        ("Prix", "ColPrixVente", c => c.Prix, (c, v) => c with { Prix = v }),
        ("Unite", "ColUniteVente", c => c.Unite, (c, v) => c with { Unite = v }),
        ("PrixRevient", "ColPrixRevient", c => c.PrixRevient, (c, v) => c with { PrixRevient = v }),
        ("NumeroAdresse", "ColNAdrLivr", c => c.NumeroAdresse, (c, v) => c with { NumeroAdresse = v }),
        ("Texte1", "ColTexteCom1", c => c.Texte1, (c, v) => c with { Texte1 = v }),
        ("Texte2", "ColTexteCom2", c => c.Texte2, (c, v) => c with { Texte2 = v }),
        ("Texte3", "ColTexteCom3", c => c.Texte3, (c, v) => c with { Texte3 = v }),
        ("Texte4", "ColTexteCom4", c => c.Texte4, (c, v) => c with { Texte4 = v }),
        ("Texte5", "ColTexteCom5", c => c.Texte5, (c, v) => c with { Texte5 = v }),
        ("NumeroPose", "ColNPose", c => c.NumeroPose, (c, v) => c with { NumeroPose = v }),
        ("CodeSousReference", "ColCodeSousRef", c => c.CodeSousReference, (c, v) => c with { CodeSousReference = v }),
        ("Marque", "ColMarque", c => c.Marque, (c, v) => c with { Marque = v }),
        ("DesignationDossier", "ColDesignationDossier", c => c.DesignationDossier, (c, v) => c with { DesignationDossier = v }),
        ("DesignationSousReference", "ColDesignationSousRef", c => c.DesignationSousReference, (c, v) => c with { DesignationSousReference = v }),
        ("RefCommandeClientFinal", "ColRefCdeClientFinal", c => c.RefCommandeClientFinal, (c, v) => c with { RefCommandeClientFinal = v }),
        ("CodeEmballageClientFinal", "ColCodeEmbClientFinal", c => c.CodeEmballageClientFinal, (c, v) => c with { CodeEmballageClientFinal = v }),
        ("CodeClientFinal", "ColCodeClientFinal", c => c.CodeClientFinal, (c, v) => c with { CodeClientFinal = v }),
        ("RefDossierHorticole", "ColRefDossierHorti", c => c.RefDossierHorticole, (c, v) => c with { RefDossierHorticole = v }),
        ("RefProduitClientFinal", "ColRefProduitClientFinal", c => c.RefProduitClientFinal, (c, v) => c with { RefProduitClientFinal = v }),
    ];

    internal static string EcrireColonnes(ColonnesImport c) =>
        string.Join(";", Colonnes.Where(x => x.Lire(c) > 0).Select(x => $"{x.Nom}={x.Lire(c)}"));

    internal static ColonnesImport LireColonnes(string texte)
    {
        var c = new ColonnesImport();
        foreach (var paire in (texte ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var i = paire.IndexOf('=');
            if (i <= 0 || !int.TryParse(paire[(i + 1)..], out var n)) continue;
            var nom = paire[..i];
            foreach (var x in Colonnes)
                if (string.Equals(x.Nom, nom, StringComparison.OrdinalIgnoreCase)) c = x.Ecrire(c, n);
        }
        return c;
    }

    internal static string CodeGeneration(GenerationLignes g) => g switch
    {
        GenerationLignes.ALaDemande => "D",
        GenerationLignes.Appels => "A",
        GenerationLignes.AppelsSurExistantes => "E",
        _ => "2",
    };

    internal static GenerationLignes Generation(string? code) => (code ?? "").Trim().ToUpperInvariant() switch
    {
        "D" => GenerationLignes.ALaDemande,
        "A" => GenerationLignes.Appels,
        "E" => GenerationLignes.AppelsSurExistantes,
        _ => GenerationLignes.ALaDemandeEtAppels,   // « 2 », valeur par défaut du WinDev
    };

    internal static string LibelleGeneration(GenerationLignes g) => g switch
    {
        GenerationLignes.ALaDemande => "Une ligne « à la demande » par article",
        GenerationLignes.Appels => "Une ligne normale par ligne du fichier",
        GenerationLignes.AppelsSurExistantes => "Appels sur les lignes « à la demande » existantes",
        _ => "Ligne « à la demande » soldée et un appel par ligne du fichier",
    };

    // Texte d'un .ini : les fichiers du WinDev sont en Windows-1252 ; un fichier UTF-8 se lit aussi
    internal static string DecoderIni(byte[] contenu)
    {
        try { return new System.Text.UTF8Encoding(false, true).GetString(contenu).TrimStart('﻿'); }
        catch (System.Text.DecoderFallbackException)
        {
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            return System.Text.Encoding.GetEncoding(1252).GetString(contenu);
        }
    }

    // Devis saisi « n°/version/hypothèse » ; vide = pas de devis ; faux si la forme est incorrecte
    internal static bool LireDevis(string? saisie, out ReferenceDevis? devis)
    {
        devis = null;
        if (string.IsNullOrWhiteSpace(saisie)) return true;
        var parties = saisie.Split('/', StringSplitOptions.TrimEntries);
        if (parties.Length != 3 || !int.TryParse(parties[0], out var n) || !int.TryParse(parties[1], out var v)
            || !int.TryParse(parties[2], out var h) || n <= 0 || v < 0 || h < 0)
            return false;
        devis = new ReferenceDevis(n, v, h);
        return true;
    }

    // ------------------------------------------------------------------
    // ImportCde.Ini : une section [TraitementN] (ou [Traitement<nom>]) par modèle ; les clés sont celles d'InitVarTraitement
    // ------------------------------------------------------------------
    internal static List<ModeleImport> LireIni(string contenu)
    {
        var sections = new List<(string Nom, Dictionary<string, string> Cles)>();
        Dictionary<string, string>? courante = null;
        foreach (var brute in (contenu ?? "").Replace("\r", "").Split('\n'))
        {
            var ligne = brute.Trim();
            if (ligne == "" || ligne.StartsWith(';')) continue;
            if (ligne.StartsWith('[') && ligne.EndsWith(']'))
            {
                courante = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                sections.Add((ligne[1..^1].Trim(), courante));
                continue;
            }
            var egal = ligne.IndexOf('=');
            if (courante is not null && egal > 0) courante[ligne[..egal].Trim()] = ligne[(egal + 1)..].Trim();
        }

        var modeles = new List<ModeleImport>();
        foreach (var (nom, k) in sections)
        {
            if (!nom.StartsWith("Traitement", StringComparison.OrdinalIgnoreCase) || !k.ContainsKey("Nom")) continue;
            int N(string cle) => k.TryGetValue(cle, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 0;
            bool O(string cle) => k.TryGetValue(cle, out var v) && v.Trim().Equals("O", StringComparison.OrdinalIgnoreCase);
            var colonnes = new ColonnesImport();
            foreach (var x in Colonnes) colonnes = x.Ecrire(colonnes, N(x.CleIni));
            var modele = new ModeleImport
            {
                Nom = k["Nom"],
                Type = N("TypeTraitement") == 2 ? TypeImport.Planches : TypeImport.Detail,
                Generation = Generation(k.GetValueOrDefault("GenLigne")),
                ReferenceImprimee = k.GetValueOrDefault("RefArt", "").Trim().Equals("R", StringComparison.OrdinalIgnoreCase),
                LigneTitres = N("NLigneEntete"),
                PremiereLigne = N("NLigneDebut"),
                PlancheColonneDe = N("ColonneDe"),
                PlancheColonneA = N("ColonneA"),
                PlancheLigneAppel = N("LigneNAppelPlanche"),
                PlancheLigneQuantite = N("LigneQteGlobale"),
                Colonnes = colonnes,
                DesignationArticle = O("IntDesLigneCde"),
                PrixArticle = O("IntPrixVente"),
                UniteArticle = O("IntUniteVente"),
                PrixRevientArticle = O("IntPrixRevient"),
            };
            // Copies identiques d'un même modèle (« OXADIS 1 Copie ») : gardées, elles portent un autre nom
            modeles.Add(modele);
        }
        return modeles;
    }

    // ------------------------------------------------------------------
    // Paramétrage minimal (R1) : ce qui manque empêche toute analyse
    // ------------------------------------------------------------------
    internal static List<string> Controler(ModeleImport m)
    {
        var erreurs = new List<string>();
        void E(bool condition, string message) { if (condition) erreurs.Add(message); }
        var c = m.Colonnes;
        E(string.IsNullOrWhiteSpace(m.Nom), "Le nom du modèle doit être renseigné.");
        E(m.PremiereLigne <= 0, "La première ligne de données doit être renseignée.");
        E(m.LigneTitres > 0 && m.PremiereLigne > 0 && m.LigneTitres >= m.PremiereLigne, "La ligne des titres doit précéder la première ligne de données.");
        E(c.Article == 0, "La colonne de l'article doit être renseignée.");
        E(c.DateLivraison == 0, "La colonne de la date de livraison doit être renseignée.");
        var planches = m.Type == TypeImport.Planches;
        var existantes = !planches && m.Generation == GenerationLignes.AppelsSurExistantes;
        E(!planches && c.Quantite == 0, "La colonne de la quantité doit être renseignée.");
        E(!existantes && c.Prix == 0 && !m.PrixArticle, "La colonne du prix doit être renseignée (ou le prix repris de la fiche article).");
        E(!planches && m.Generation is GenerationLignes.Appels or GenerationLignes.ALaDemandeEtAppels && c.NumeroAppel == 0,
            "La colonne du n° d'appel doit être renseignée.");
        E(existantes && c.NumeroAdresse == 0, "La colonne du n° d'adresse de livraison doit être renseignée.");
        if (planches)
        {
            E(m.PlancheColonneDe <= 0 || m.PlancheColonneA < m.PlancheColonneDe, "Les colonnes des planches (de… à…) doivent être renseignées.");
            E(m.PlancheLigneAppel <= 0, "La ligne du n° d'appel des planches doit être renseignée.");
            E(m.PlancheLigneQuantite <= 0, "La ligne de la quantité des planches doit être renseignée.");
            E(c.CodeSousReference == 0, "La colonne du code de la sous-référence doit être renseignée.");
            E(c.DesignationSousReference == 0, "La colonne de la désignation de la sous-référence doit être renseignée.");
            E(m.PlancheLigneAppel >= m.PremiereLigne || m.PlancheLigneQuantite >= m.PremiereLigne,
                "Les lignes du n° d'appel et de la quantité des planches doivent précéder la première ligne de données.");
        }
        return erreurs;
    }
}

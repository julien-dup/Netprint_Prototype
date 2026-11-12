using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;

namespace NetPrint.Modules.Ventes.Services.Import;

// =====================================================================
// Moteur de l'import (sans base) : du fichier et du modèle aux lignes de commande à créer, avec les anomalies.
// Reprise de Traitement / EcritFichierDetail / EcritFichierSousRef du WinDev ImportCommande (fiche R4-R11) :
//   - lignes consécutives du même article regroupées (R5) ; lignes sans article ignorées ;
//   - D : une ligne « à la demande » par groupe (quantité = somme) ;
//   - 2 : une ligne « à la demande » par groupe, soldée par ses appels, et un appel par ligne du fichier ;
//   - A : une ligne normale par ligne du fichier ;
//   - E : un appel par ligne du fichier sur la ligne « à la demande » non soldée de l'article déjà dans la commande ;
//   - planches : une ligne « à la demande » par groupe et un appel par colonne de planche non vide (quantité = somme des
//     poses × quantité de la planche), chaque pose non nulle donnant une sous-référence (NEG100S).
// Écarts volontaires (le WinDev écrivait dans NEGIMP sans contrôle, NEG520 rattrapait ou pas) :
//   - un appel (modes 2 et A) prend la date et le n° d'appel de SA ligne du fichier (le WinDev donnait à tous les appels
//     d'un groupe la date de la dernière ligne) ; en mode A, le prix aussi ;
//   - le prix de la fiche article (IntPrixVente) vaut dans tous les modes (le WinDev ne l'appliquait qu'en mode A) ;
//   - « non fractionnable » suit la saisie (AFRACC = N) : une quantité qui n'est pas un multiple du conditionnement est
//     refusée sauf arrondi demandé (le WinDev refusait tout article dont AFRACC ≠ O, même sur un multiple) ;
//   - montant de la ligne calculé (le WinDev écrivait 0, sauf en mode E) ; commission, maxi, norme, emplacement et
//     textes de l'article complétés comme dans la saisie d'une ligne ;
//   - une référence imprimée portée par plusieurs articles : parmi ceux du client de la commande (sinon refus), un non
//     remplacé (AREMPL = N) en priorité, puis le plus grand code, avec avertissement (le WinDev prenait le premier rendu
//     par la requête, sans tri).
// =====================================================================
internal static class MoteurImportCommande
{
    // Article lu en base pour une valeur de la colonne article
    internal sealed record ArticleImport(string Code, string Indice, string ReferenceImprimee, decimal PrixVente, ArticleLigne Fiche);

    // Ligne « à la demande » non soldée déjà dans la commande (mode E)
    internal sealed record LigneALaDemande(int Numero, LigneSaisie Ligne);

    internal sealed record Referentiel(
        ContexteLigne Contexte,
        IReadOnlyDictionary<string, IReadOnlyList<ArticleImport>> Articles,   // clé : valeur de la colonne article
        IReadOnlyDictionary<string, long> Tnums,                              // unités de vente existantes (AA00083 UV)
        IReadOnlySet<int> Adresses,                                           // n° d'adresse du client (A500F)
        IReadOnlyList<LigneALaDemande> LignesALaDemande,
        int LignesExistantes,
        int DerniereLigne,
        bool DevisExiste,
        bool ClientEdi,
        DateOnly Aujourdhui);

    internal sealed record SousReference(int NumeroPose, string Code, string Marque, int Quantite, string DesignationDossier,
        string Designation, string RefCommande, string CodeEmballage, int NombrePoses, string CodeClient, string RefDossier,
        string RefProduit);

    internal sealed class LigneGeneree
    {
        public int Rang { get; init; }
        public int LigneFichier { get; init; }
        public int? RangOrigine { get; init; }                // appel d'une ligne « à la demande » créée par l'import
        public required LigneSaisie Ligne { get; init; }      // LigneOrigine renseigné pour un appel sur une ligne existante (E)
        public required ArticleLigne Fiche { get; init; }
        public long Tnum { get; set; }
        public List<SousReference> SousReferences { get; } = [];
    }

    internal sealed record Resultat(List<LigneGeneree> Lignes, List<AnomalieImport> Anomalies);

    internal const string UniteParDefaut = "LM";   // le mille, comme le WinDev

    // Valeurs de la colonne article à lire en base (référence imprimée telle quelle, code article en majuscules)
    internal static IReadOnlyList<string> ValeursArticles(FeuilleImport f, ModeleImport m) =>
        Enumerable.Range(Math.Max(1, m.PremiereLigne), Math.Max(0, f.NombreLignes - Math.Max(1, m.PremiereLigne) + 1))
            .Select(i => CleArticle(f.Texte(i, m.Colonnes.Article), m)).Where(v => v != "").Distinct().ToList();

    internal static string CleArticle(string valeur, ModeleImport m) => m.ReferenceImprimee ? valeur.Trim() : valeur.Trim().ToUpperInvariant();

    // Unités dont le diviseur doit être lu : le mille, celles des articles et celles du fichier
    internal static IReadOnlyList<string> UnitesUtiles(FeuilleImport f, ModeleImport m, IEnumerable<ArticleImport> articles,
        IEnumerable<LigneALaDemande>? existantes = null)
    {
        var unites = new HashSet<string>(StringComparer.Ordinal) { UniteParDefaut };
        foreach (var l in existantes ?? []) if (l.Ligne.Unite != "") unites.Add(l.Ligne.Unite);
        foreach (var a in articles) if (a.Fiche.Unite != "") unites.Add(a.Fiche.Unite);
        if (m.Colonnes.Unite > 0)
            for (var i = m.PremiereLigne; i <= f.NombreLignes; i++)
                if (f.Texte(i, m.Colonnes.Unite).ToUpperInvariant() is { Length: > 0 and <= 2 } u) unites.Add(u);
        return [.. unites];
    }

    // ------------------------------------------------------------------
    internal static Resultat Generer(FeuilleImport f, OptionsImport o, Referentiel r)
    {
        var m = o.Modele;
        var anomalies = new List<AnomalieImport>();
        var lignes = new List<LigneGeneree>();
        void Bloque(int ligne, int colonne, string message) => anomalies.Add(new(ligne, colonne, message, true));
        void Avertit(int ligne, int colonne, string message) => anomalies.Add(new(ligne, colonne, message, false));

        foreach (var e in ModelesImportRegles.Controler(m)) Bloque(0, 0, e);
        if (anomalies.Count > 0) return new(lignes, anomalies);
        var c = r.Contexte;
        if (c.CodeVente == "") Bloque(0, 0, "La commande n'a pas de code ligne de vente (en-tête) : complétez l'en-tête avant l'import.");
        if (o.Devis is not null && !r.DevisExiste) Bloque(0, 0, $"Le devis {o.Devis.Libelle} n'existe pas pour ce client.");
        var existantes = m.Type == TypeImport.Detail && m.Generation == GenerationLignes.AppelsSurExistantes;
        if (!existantes && o.Adresse == AdresseImport.Numero)
        {
            if (o.NumeroAdresse is not > 0) Bloque(0, 0, "Saisissez le n° d'adresse de livraison des lignes.");
            else if (!r.Adresses.Contains(o.NumeroAdresse.Value)) Bloque(0, 0, $"L'adresse de livraison n° {o.NumeroAdresse} n'existe pas pour ce client.");
        }
        if (m.PremiereLigne > f.NombreLignes) Bloque(0, 0, $"Le fichier n'a pas de données à partir de la ligne {m.PremiereLigne}.");
        if (!existantes && r.LignesExistantes > 0)
            Avertit(0, 0, $"La commande contient déjà {r.LignesExistantes} ligne(s) : les lignes importées s'ajouteront après.");
        if (anomalies.Any(a => a.Bloquante)) return new(lignes, anomalies);

        // --- Article de chaque ligne du fichier (R4) ---
        var articles = new Dictionary<int, ArticleImport>();
        var colArticle = m.Colonnes.Article;
        var choix = new Dictionary<string, (ArticleImport? Article, string? Refus, string? Avertissement)>(StringComparer.Ordinal);
        for (var i = m.PremiereLigne; i <= f.NombreLignes; i++)
        {
            var cle = CleArticle(f.Texte(i, colArticle), m);
            if (cle == "") continue;
            if (!choix.TryGetValue(cle, out var choisi)) choix[cle] = choisi = ChoisirArticle(cle, m, r);
            var (article, refus, avertissement) = choisi;
            if (refus is not null) { Bloque(i, colArticle, refus); continue; }
            if (avertissement is not null) Avertit(i, colArticle, avertissement);
            var refuse = false;
            foreach (var (bloquant, message) in ControlerArticle(article!, c))
            {
                anomalies.Add(new(i, colArticle, message, bloquant));
                refuse |= bloquant;
            }
            if (!refuse) articles[i] = article!;
        }

        // --- Génération (lignes valides seulement : une ligne en anomalie n'empêche pas d'analyser les autres) ---
        var gen = new Generation(f, o, r, lignes, anomalies, articles);
        if (m.Type == TypeImport.Planches) gen.Planches();
        else if (existantes) gen.SurExistantes();
        else gen.Detail();

        // --- Contrôles des lignes générées ---
        foreach (var l in lignes) ControlerLigne(l, r, anomalies);
        if (r.DerniereLigne + lignes.Count > 999)
            Bloque(0, 0, $"L'import créerait {lignes.Count} lignes : la commande dépasserait 999 lignes (dernière ligne actuelle : {r.DerniereLigne}).");
        if (lignes.Count == 0 && !anomalies.Any(a => a.Bloquante)) Bloque(0, 0, "Aucune ligne à importer : vérifiez le modèle (colonnes, première ligne).");
        return new(lignes, anomalies);
    }

    internal const string ReferenceMultiple =
        "Référence imprimée portée par plusieurs articles du client : le plus grand code est retenu.";

    internal static bool EstDuClient(ArticleLigne a, ContexteLigne c) => a.CompteGeneral == c.CompteGeneral && a.CompteClient == c.CompteClient;

    // Référence imprimée : articles non clôturés de cette référence. S'il y en a plusieurs (règle de David, 12/11) : seuls
    // ceux du client de la commande comptent (refus s'il n'y en a aucun) ; parmi eux, en priorité les non remplacés
    // (AREMPL = N), puis, s'il en reste plusieurs, le plus grand code (SPF010 n'a pas de date de création), avec un
    // avertissement. C'est le choix constaté dans les commandes VYNEX importées par le WinDev (fichier « Etude Smic »,
    // commande 24729/9 en société 11 : 49 références sur 49), où chaque campagne recrée les articles sous la même référence.
    internal static (ArticleImport? Article, string? Refus, string? Avertissement) ChoisirArticle(string cle, ModeleImport m, Referentiel r)
    {
        var candidats = r.Articles.GetValueOrDefault(cle) ?? [];
        if (candidats.Count == 0)
            return (null, m.ReferenceImprimee ? $"Aucun article actif n'a la référence imprimée « {cle} »." : $"L'article « {cle} » n'existe pas.", null);
        if (candidats.Count == 1) return (candidats[0], null, null);
        var duClient = candidats.Where(a => EstDuClient(a.Fiche, r.Contexte)).ToList();
        if (duClient.Count == 0)
            return (null, $"La référence imprimée « {cle} » est portée par plusieurs articles ({string.Join(", ", candidats.Select(a => a.Code))}), "
                          + "aucun au client de la commande : importez par code article ou rendez la référence unique.", null);
        var nonRemplaces = duClient.Where(a => a.Fiche.Remplacement == "N").ToList();
        var choix = nonRemplaces.Count > 0 ? nonRemplaces : duClient;
        if (choix.Count == 1) return (choix[0], null, null);
        // Codes numériques cadrés ou non : la longueur d'abord (« 10000 » est plus récent que « 9999 »)
        var retenu = choix.OrderBy(a => a.Code.Length).ThenBy(a => a.Code, StringComparer.Ordinal).ThenBy(a => a.Indice, StringComparer.Ordinal).Last();
        return (retenu, null, ReferenceMultiple);
    }

    // Contrôles de CTL520 propres à l'article (bloquant, message)
    internal static IEnumerable<(bool, string)> ControlerArticle(ArticleImport a, ContexteLigne c)
    {
        var f = a.Fiche;
        if (f.Remplacement == "C") yield return (true, MessagesLigne.ArticleCloture + $" ({a.Code})");
        if (a.Code.Length > 0 && a.Code.Trim('9') == "") yield return (true, "Les articles libres (999…) ne s'importent pas.");
        if (c.TypeCommande == TypesCommande.Negoce && f.Type != "1" || c.TypeCommande == TypesCommande.ProduitFini && f.Type != "2")
            yield return (true, MessagesLigne.TypeArticle + $" ({a.Code})");
        else if (c.TypeCommande == TypesCommande.ProduitFini && f.TypeFacturation != c.TypeFacturation)
            yield return (true, MessagesLigne.FacturationArticle + $" ({a.Code})");
        if (f.Nomenclature) yield return (true, $"L'article {a.Code} a une nomenclature : il se saisit ligne par ligne.");
        if (f.SaisieEnUc) yield return (true, $"L'article {a.Code} se commande en UC : l'expression des quantités en UC est incompatible avec l'import.");
        if (f.Remplacement == "O") yield return (false, MessagesLigne.ArticleRemplace + $" ({a.Code})");
        if (f.Type == "2" && c.TypeFacturation is "2" or "3" && !EstDuClient(f, c))
            yield return (false, MessagesLigne.ArticleAutreClient + $" ({a.Code})");
    }

    private static void ControlerLigne(LigneGeneree g, Referentiel r, List<AnomalieImport> anomalies)
    {
        var l = g.Ligne;
        void A(bool condition, string message, bool bloquant = true)
        {
            if (condition) anomalies.Add(new(g.LigneFichier, 0, message, bloquant));
        }
        A(!r.Tnums.ContainsKey(l.Unite), $"L'unité de vente « {l.Unite} » n'existe pas.");
        A(l.NumeroAdresse is > 0 && !r.Adresses.Contains(l.NumeroAdresse.Value), $"L'adresse de livraison n° {l.NumeroAdresse} n'existe pas pour ce client.");
        A(l.Statut == StatutsLigne.Normal && l.NumeroAppel == "" && r.ClientEdi, MessagesLigne.NumeroAppelEdi);
        if (l.DateLivraison is { } d && d < r.Aujourdhui) A(true, $"Date de livraison passée ({d:dd/MM/yyyy}).", bloquant: false);
    }

    // ------------------------------------------------------------------
    private sealed class Generation(FeuilleImport f, OptionsImport o, Referentiel r, List<LigneGeneree> lignes,
        List<AnomalieImport> anomalies, IReadOnlyDictionary<int, ArticleImport> articles)
    {
        private readonly ModeleImport m = o.Modele;
        private ColonnesImport Col => m.Colonnes;

        private int bloquantes = anomalies.Count(a => a.Bloquante);

        private void Bloque(int ligne, int colonne, string message)
        {
            anomalies.Add(new(ligne, colonne, message, true));
            bloquantes++;
        }

        // Groupes de lignes consécutives du même article (lignes vides ignorées) ; null si une ligne du groupe est refusée
        private List<(int Debut, int Fin, ArticleImport? Article)> Groupes()
        {
            var groupes = new List<(int, int, ArticleImport?)>();
            string? cle = null;
            var debut = 0;
            for (var i = m.PremiereLigne; i <= f.NombreLignes + 1; i++)
            {
                var v = i <= f.NombreLignes ? CleArticle(f.Texte(i, Col.Article), m) : "";
                if (v != "" && v == cle) continue;
                if (cle is { Length: > 0 }) groupes.Add((debut, i - 1, articles.GetValueOrDefault(debut)));
                cle = v;
                debut = i;
            }
            return groupes;
        }

        // Quantité d'une cellule : entier positif (vide refusé si obligatoire)
        private int? Quantite(int ligne, int colonne, bool obligatoire = true)
        {
            if (!f.Nombre(ligne, colonne, out var q)) { Bloque(ligne, colonne, $"Quantité illisible « {f.Texte(ligne, colonne)} »."); return null; }
            if (q is null or 0)
            {
                if (obligatoire) Bloque(ligne, colonne, "La quantité doit être renseignée.");
                return null;
            }
            if (q < 0 || q != Math.Floor(q.Value) || q > 99_999_999) { Bloque(ligne, colonne, $"Quantité invalide ({q})."); return null; }
            return (int)q.Value;
        }

        // Arrondi au conditionnement (R8) : demandé et article non fractionnable ; sinon un non-multiple est refusé
        private int? Arrondir(int quantite, ArticleImport a, int ligne, int colonne)
        {
            var fiche = a.Fiche;
            if (fiche.FractionnableCommande || fiche.Emballage <= 0 || quantite % fiche.Emballage == 0) return quantite;
            if (o.Arrondi) return (quantite + fiche.Emballage - 1) / fiche.Emballage * fiche.Emballage;
            Bloque(ligne, colonne, $"Article {a.Code} non fractionnable à la commande : {quantite:N0} n'est pas un multiple de {fiche.Emballage:N0} "
                                   + "(cochez « Arrondir au conditionnement » ou corrigez le fichier).");
            return null;
        }

        private DateOnly? Date(int ligne)
        {
            if (!f.Date(ligne, Col.DateLivraison, out var d)) { Bloque(ligne, Col.DateLivraison, $"Date illisible « {f.Texte(ligne, Col.DateLivraison)} »."); return null; }
            if (d is null) Bloque(ligne, Col.DateLivraison, "La date de livraison doit être renseignée.");
            return d;
        }

        // Prix de vente : fiche article (si demandé) ou fichier ; obligatoire
        private decimal? Prix(int ligne, ArticleImport a)
        {
            if (m.PrixArticle)
            {
                if (a.PrixVente > 0) return a.PrixVente;
                Bloque(ligne, Col.Article, $"L'article {a.Code} n'a pas de prix de vente sur sa fiche.");
                return null;
            }
            if (!f.Nombre(ligne, Col.Prix, out var p)) { Bloque(ligne, Col.Prix, $"Prix illisible « {f.Texte(ligne, Col.Prix)} »."); return null; }
            if (p is not > 0) { Bloque(ligne, Col.Prix, "Le prix de vente doit être renseigné."); return null; }
            return Math.Round(p.Value, 4, MidpointRounding.AwayFromZero);
        }

        // Prix de revient (prix de cession DNPXCE) : fiche article, colonne, ou valeur saisie à l'import
        private decimal? PrixRevient(int ligne, ArticleImport a)
        {
            if (m.PrixRevientArticle) return a.Fiche.PrixRevient > 0 ? a.Fiche.PrixRevient : null;
            if (Col.PrixRevient > 0 && f.Nombre(ligne, Col.PrixRevient, out var p) && p > 0) return p;
            return o.PrixRevient is > 0 ? o.PrixRevient : null;
        }

        // Unité : mode A, fiche article ou colonne ; sinon colonne, puis le mille (comme le WinDev)
        private string Unite(int ligne, ArticleImport a)
        {
            if (m.UniteArticle && m.Type == TypeImport.Detail && m.Generation == GenerationLignes.Appels && a.Fiche.Unite != "") return a.Fiche.Unite;
            var u = Col.Unite > 0 ? f.Texte(ligne, Col.Unite).ToUpperInvariant() : "";
            return u != "" ? u : UniteParDefaut;
        }

        private string Designation(int ligne, ArticleImport a)
        {
            if (m.DesignationArticle || Col.Designation == 0 || m.Type == TypeImport.Planches) return a.Fiche.Designation;
            var d = f.Texte(ligne, Col.Designation);
            return d != "" ? d : a.Fiche.Designation;
        }

        private string Textes(int ligne) =>
            string.Join("\n", new[] { Col.Texte1, Col.Texte2, Col.Texte3, Col.Texte4, Col.Texte5 }
                .Select(col => col > 0 ? Coupe(f.Texte(ligne, col), 40) : "")).TrimEnd('\n');

        private static string Coupe(string v, int n) => v.Length > n ? v[..n] : v;

        // Nouvelle ligne de la commande (valeurs par défaut de la saisie, adresse choisie à l'import)
        private LigneSaisie Nouvelle(ArticleImport a, string statut)
        {
            var l = SaisieLignesService.Nouvelle(r.Contexte);
            l.Statut = statut;
            l.Article = a.Code;
            l.Indice = a.Indice;
            l.Devis = o.Devis;
            l.PrixSaisi = true;
            switch (o.Adresse)
            {
                case AdresseImport.Numero:
                    l.NumeroAdresse = o.NumeroAdresse;
                    l.AdresseRaisonSociale = "";
                    break;
                case AdresseImport.Aucune:   // DNLIGA = 0 sans adresse libre : siège du client
                    l.AdresseSiege = true;
                    l.NumeroAdresse = null;
                    l.AdresseRaisonSociale = "";
                    break;
            }
            return l;
        }

        private LigneGeneree Ajouter(int ligneFichier, LigneSaisie l, ArticleImport a, int? rangOrigine = null, bool completer = true)
        {
            var normalisee = SaisieLignesService.Normaliser(l);
            if (normalisee.Statut == StatutsLigne.Normal) normalisee.DateAppel = r.Aujourdhui;
            var tnum = r.Tnums.GetValueOrDefault(normalisee.Unite);
            if (completer)
            {
                // Désignation et unité de l'import conservées (l'article est réputé déjà complété)
                normalisee.ArticleComplete = $"{normalisee.Article}|{normalisee.Indice}";
                normalisee = SaisieLignesService.Completer(r.Contexte, normalisee, a.Fiche, null, tnum, r.Aujourdhui);
            }
            else normalisee.Montant = MoteurPrixCommande.Montant(normalisee.PrixNet, normalisee.Quantite ?? 0, tnum);
            var g = new LigneGeneree { Rang = lignes.Count + 1, LigneFichier = ligneFichier, RangOrigine = rangOrigine, Ligne = normalisee, Fiche = a.Fiche, Tnum = tnum };
            lignes.Add(g);
            return g;
        }

        // --- Type détail : modes D, 2, A ---
        public void Detail()
        {
            foreach (var (debut, fin, a) in Groupes())
            {
                if (a is null) continue;
                var erreursAvant = bloquantes;
                if (m.Generation == GenerationLignes.Appels)
                {
                    for (var i = debut; i <= fin; i++)
                    {
                        var avant = bloquantes;
                        var q = Quantite(i, Col.Quantite) is { } brute ? Arrondir(brute, a, i, Col.Quantite) : null;
                        var d = Date(i);
                        var p = Prix(i, a);
                        if (bloquantes > avant) continue;
                        var l = Nouvelle(a, StatutsLigne.Normal);
                        (l.Quantite, l.DateLivraison, l.PrixBrut) = (q, d, p);
                        l.Designation = Designation(i, a);
                        l.Unite = Unite(i, a);
                        l.PrixCession = PrixRevient(i, a);
                        l.NumeroAppel = f.Texte(i, Col.NumeroAppel);
                        l.Texte = Textes(i);
                        Ajouter(i, l, a);
                    }
                    continue;
                }

                // D et 2 : quantités de chaque ligne du groupe ; prix et date de la dernière ligne (R5)
                var quantites = new List<(int Ligne, int Quantite, DateOnly? Date)>();
                for (var i = debut; i <= fin; i++)
                {
                    var avant = bloquantes;
                    var brute = Quantite(i, Col.Quantite);
                    var q = brute is null ? null : m.Generation == GenerationLignes.ALaDemandeEtAppels ? Arrondir(brute.Value, a, i, Col.Quantite) : brute;
                    var d = Date(i);
                    if (bloquantes == avant) quantites.Add((i, q!.Value, d));
                }
                var prix = Prix(fin, a);
                if (bloquantes > erreursAvant) continue;

                // D : le total du groupe est arrondi ; 2 : chaque appel l'a été, la ligne « à la demande » en est la somme
                var total = quantites.Sum(x => x.Quantite);
                if (m.Generation == GenerationLignes.ALaDemande)
                {
                    if (Arrondir(total, a, fin, Col.Quantite) is not { } arrondi) continue;
                    total = arrondi;
                }

                var origine = Nouvelle(a, StatutsLigne.ALaDemande);
                origine.Quantite = total;
                origine.DateLivraison = quantites[^1].Date;
                origine.PrixBrut = prix;
                origine.Designation = Designation(debut, a);
                origine.Unite = Unite(debut, a);
                origine.PrixCession = PrixRevient(debut, a);
                origine.Texte = Textes(debut);
                var go = Ajouter(debut, origine, a);
                if (m.Generation == GenerationLignes.ALaDemande) continue;

                // 2 : un appel par ligne du fichier, au prix et à l'unité de la ligne « à la demande » (moteur des appels)
                foreach (var (i, q, d) in quantites)
                {
                    var appel = go.Ligne.Copier();
                    appel.Statut = StatutsLigne.Normal;
                    appel.Quantite = q;
                    appel.DateLivraison = d;
                    appel.NumeroAppel = f.Texte(i, Col.NumeroAppel);
                    appel.MaxiLivrable = null;
                    appel.MaxiSaisi = false;
                    appel.Texte = Textes(i) is { Length: > 0 } t ? t : go.Ligne.Texte;
                    Ajouter(i, appel, a, go.Rang, completer: false);
                }
            }
        }

        // --- Mode E : un appel par ligne du fichier sur la ligne « à la demande » existante de l'article ---
        public void SurExistantes()
        {
            var appele = new Dictionary<int, int>();   // n° de la ligne d'origine → quantité appelée par l'import
            for (var i = m.PremiereLigne; i <= f.NombreLignes; i++)
            {
                if (!articles.TryGetValue(i, out var a)) continue;
                var avant = bloquantes;
                var origine = r.LignesALaDemande.FirstOrDefault(x => x.Ligne.Article == a.Code && x.Ligne.Indice == a.Indice);
                if (origine is null) Bloque(i, Col.Article, $"Aucune ligne « à la demande » non soldée de l'article {a.Code} dans la commande.");
                var q = Quantite(i, Col.Quantite) is { } brute ? Arrondir(brute, a, i, Col.Quantite) : null;
                var d = Date(i);
                int? adresse = null;
                if (!f.Nombre(i, Col.NumeroAdresse, out var na) || na is not > 0 || na != Math.Floor(na.Value))
                    Bloque(i, Col.NumeroAdresse, "Le n° d'adresse de livraison doit être renseigné.");
                else adresse = (int)na.Value;
                if (bloquantes > avant) continue;

                var appel = origine!.Ligne.Copier();
                appel.NumeroLigne = 0;
                appel.Statut = StatutsLigne.Normal;
                appel.LigneOrigine = origine.Numero;
                appel.Quantite = q;
                appel.DateLivraison = d;
                appel.DateConfirmee = null;
                appel.NumeroAdresse = adresse;
                appel.AdresseSiege = false;
                appel.AdresseRaisonSociale = appel.AdresseRue1 = appel.AdresseRue2 = appel.AdresseCodePostal = appel.AdresseVille = appel.AdressePays = "";
                if (Col.NumeroAppel > 0 && f.Texte(i, Col.NumeroAppel) is { Length: > 0 } n) appel.NumeroAppel = n;
                appel.MaxiLivrable = null;
                appel.MaxiSaisi = false;
                appel.QuantiteLivree = appel.QuantiteFacturee = appel.QuantiteOrigine = 0;
                appel.Soldee = false;
                Ajouter(i, appel, a, completer: false);
                appele[origine.Numero] = appele.GetValueOrDefault(origine.Numero) + q!.Value;
            }
            // Dépassement du reste à appeler : signalé seulement (R7)
            foreach (var (numero, quantite) in appele)
            {
                var o = r.LignesALaDemande.First(x => x.Numero == numero);
                if (quantite > (o.Ligne.Quantite ?? 0))
                    anomalies.Add(new(0, 0, $"Pour l'article {o.Ligne.Article}, la quantité des appels ({quantite:N0}) dépasse le reste à appeler de la ligne {numero} ({o.Ligne.Quantite:N0}).", false));
            }
        }

        // --- Planches de sous-références ---
        public void Planches()
        {
            // Quantité et n° d'appel de chaque planche
            var planches = new List<(int Colonne, int Quantite, string Appel)>();
            for (var k = m.PlancheColonneDe; k <= m.PlancheColonneA; k++)
            {
                if (!f.Nombre(m.PlancheLigneQuantite, k, out var qp)) { Bloque(m.PlancheLigneQuantite, k, $"Quantité de planche illisible « {f.Texte(m.PlancheLigneQuantite, k)} »."); continue; }
                if (qp is < 0 or > 99_999_999 || qp is { } q && q != Math.Floor(q))
                {
                    Bloque(m.PlancheLigneQuantite, k, $"Quantité de planche invalide ({qp}).");
                    continue;
                }
                planches.Add((k, (int)(qp ?? 0), f.Texte(m.PlancheLigneAppel, k)));
            }

            foreach (var (debut, fin, a) in Groupes())
            {
                if (a is null) continue;
                var avant = bloquantes;
                var date = Date(fin);
                var prix = Prix(fin, a);

                // Poses de chaque sous-référence sur chaque planche
                var poses = new Dictionary<(int Ligne, int Colonne), int>();
                for (var j = debut; j <= fin; j++)
                    foreach (var (k, _, _) in planches)
                    {
                        if (!f.Nombre(j, k, out var n)) { Bloque(j, k, $"Nombre de poses illisible « {f.Texte(j, k)} »."); continue; }
                        if (n is null or 0) continue;
                        if (n < 0 || n != Math.Floor(n.Value) || n > 999) { Bloque(j, k, $"Nombre de poses invalide ({n})."); continue; }
                        poses[(j, k)] = (int)n.Value;
                        if (f.Vide(j, Col.CodeSousReference)) Bloque(j, Col.CodeSousReference, "Le code de la sous-référence doit être renseigné.");
                    }
                if (bloquantes > avant) continue;

                // Appels : planches où le groupe a des poses
                var appels = new List<(int Colonne, int Quantite, string Appel, List<SousReference> Sous)>();
                foreach (var (k, quantitePlanche, numeroAppel) in planches)
                {
                    var total = Enumerable.Range(debut, fin - debut + 1).Sum(j => poses.GetValueOrDefault((j, k)));
                    if (total == 0) continue;
                    if (quantitePlanche == 0)
                    {
                        anomalies.Add(new(m.PlancheLigneQuantite, k, $"La planche {FeuilleImport.Lettre(k)} a des poses mais pas de quantité : elle est ignorée.", false));
                        continue;
                    }
                    var produit = (long)total * quantitePlanche;
                    if (produit > 99_999_999)
                    {
                        Bloque(m.PlancheLigneQuantite, k, $"Quantité de l'appel de la planche {FeuilleImport.Lettre(k)} trop grande ({produit:N0}).");
                        continue;
                    }
                    if (Arrondir((int)produit, a, m.PlancheLigneQuantite, k) is not { } qa) continue;
                    var sous = new List<SousReference>();
                    for (var j = debut; j <= fin; j++)
                    {
                        if (!poses.TryGetValue((j, k), out var n)) continue;
                        // Chaque sous-référence est arrondie à part, comme le WinDev : leur somme peut dépasser la quantité de l'appel
                        var qs = n * quantitePlanche;
                        if (o.Arrondi && !a.Fiche.FractionnableCommande && a.Fiche.Emballage > 0)
                            qs = (qs + a.Fiche.Emballage - 1) / a.Fiche.Emballage * a.Fiche.Emballage;
                        sous.Add(new SousReference(
                            NumeroPose: f.Nombre(j, Col.NumeroPose, out var np) && np is > 0 and <= 9999 ? (int)np.Value : 0,
                            Code: Coupe(f.Texte(j, Col.CodeSousReference), 20), Marque: Coupe(f.Texte(j, Col.Marque), 20), Quantite: qs,
                            DesignationDossier: Coupe(f.Texte(j, Col.DesignationDossier), 40),
                            Designation: Coupe(f.Texte(j, Col.DesignationSousReference), 40),
                            RefCommande: Coupe(f.Texte(j, Col.RefCommandeClientFinal), 15), CodeEmballage: Coupe(f.Texte(j, Col.CodeEmballageClientFinal), 15),
                            NombrePoses: n, CodeClient: Coupe(f.Texte(j, Col.CodeClientFinal), 15), RefDossier: Coupe(f.Texte(j, Col.RefDossierHorticole), 15),
                            RefProduit: Coupe(f.Texte(j, Col.RefProduitClientFinal), 15)));
                    }
                    appels.Add((k, qa, numeroAppel, sous));
                }
                if (bloquantes > avant || appels.Count == 0) continue;

                // Ligne « à la demande » : quantité de la colonne quantité si elle existe (comme le WinDev), sinon total des
                // appels ; elle est soldée par ses appels
                var contrat = appels.Sum(x => x.Quantite);
                if (Col.Quantite > 0)
                {
                    var somme = 0;
                    for (var j = debut; j <= fin; j++) somme += Quantite(j, Col.Quantite, obligatoire: false) ?? 0;
                    if (bloquantes > avant) continue;
                    if (somme > 0) contrat = somme;
                }
                var origine = Nouvelle(a, StatutsLigne.ALaDemande);
                origine.Quantite = contrat;
                origine.DateLivraison = date;
                origine.PrixBrut = prix;
                origine.Designation = a.Fiche.Designation;
                origine.Unite = Unite(debut, a);
                origine.PrixCession = PrixRevient(debut, a);
                var go = Ajouter(debut, origine, a);
                foreach (var (_, quantite, numeroAppel, sous) in appels)
                {
                    var appel = go.Ligne.Copier();
                    appel.Statut = StatutsLigne.Normal;
                    appel.Quantite = quantite;
                    appel.NumeroAppel = Coupe(numeroAppel, 15);
                    appel.MaxiLivrable = null;
                    appel.MaxiSaisi = false;
                    var ga = Ajouter(debut, appel, a, go.Rang, completer: false);
                    ga.SousReferences.AddRange(sous);
                }
            }
        }
    }
}

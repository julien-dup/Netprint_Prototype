using NetPrint.Modules.Logistique.Contrats;

namespace NetPrint.Modules.Logistique.Services;

// Article d'un élément en plus (SPF010) : désignation proposée, géré en stock (ASTK = O), remplacé (AREMPL = C)
internal sealed record ArticleEnPlus(string Designation, bool GereEnStock, bool Remplace);

// =====================================================================
// Éléments à facturer en plus d'un élément de BL (EXP011) : contrôles de la fenêtre F10 d'EXP010 (SPCTL, BL de négoce ou de
// produit fini), fonctions pures testées sans base. Selon le type du code ligne (FAC020.LTYPE) :
// - V (vente) : même code sur toutes les lignes de vente, article obligatoire (existant, non remplacé, non géré en stock ;
//   « 999999999999999 » = article divers), désignation (celle de l'article par défaut), unité de la table UV, quantité (sauf
//   unité LT ; 0 = celle de la ligne de vente précédente, comme le RPG), prix unitaire ;
// - P, E (port taxable, exonéré) : ni article, ni quantité, ni unité ; désignation du code ligne par défaut ; prix unitaire ;
// - texte : code ligne « 9 », désignation seule (la facturation, RPG FAC402P / FAC412 comme le prototype, ne reconnaît le texte
//   qu'au code 9 : un autre code de type T est refusé, il serait facturé comme une ligne à 0) ;
// - R (remise) : refusé.
// Écart : le RPG traitait aussi le code « T » comme du texte quel que soit son type ; ici non (en société 8, « T » est un code
// de vente).
// =====================================================================
internal static class ReglesEnPlus
{
    public const string ArticleDivers = "999999999999999";
    public const string CodeTexte = "9";
    public const int QuantiteMaximum = 99_999_999;           // HPQTE 8 chiffres
    public const decimal PrixMaximum = 9_999_999.99m;        // HPPU 9,2
    public const decimal TauxMaximum = 99.99m;               // HPTXCO 4,2

    // Lignes vides retirées, zones nettoyées, code ligne vide = code de vente du dossier (AB001.CCTYPV)
    public static List<ElementEnPlus> Normaliser(IEnumerable<ElementEnPlus> lignes, string codeVente)
    {
        var resultat = new List<ElementEnPlus>();
        foreach (var l in lignes)
        {
            (l.CodeLigne, l.Article, l.Indice, l.Designation, l.Unite) = (Net(l.CodeLigne).ToUpperInvariant(),
                Net(l.Article).ToUpperInvariant(), Net(l.Indice).ToUpperInvariant(), (l.Designation ?? "").TrimEnd(), Net(l.Unite).ToUpperInvariant());
            if (l.Vide) continue;
            if (l.CodeLigne == "") l.CodeLigne = Net(codeVente);
            resultat.Add(l);
        }
        return resultat;
    }

    // Articles des lignes de vente à lire (hors article divers)
    public static IEnumerable<(string Article, string Indice)> ArticlesALire(IEnumerable<ElementEnPlus> lignes,
        IReadOnlyDictionary<string, CodeLigneFacture> codes) =>
        lignes.Where(l => l.Article != "" && l.Article != ArticleDivers && codes.GetValueOrDefault(l.CodeLigne)?.Type == "V")
            .Select(l => (l.Article, l.Indice)).Distinct();

    // Contrôles et compléments (désignation, quantité) des lignes normalisées : erreurs bloquantes
    public static List<string> Controler(IReadOnlyList<ElementEnPlus> lignes, IReadOnlyDictionary<string, CodeLigneFacture> codes,
        IReadOnlySet<string> unites, IReadOnlyDictionary<(string Article, string Indice), ArticleEnPlus> articles)
    {
        var erreurs = new List<string>();
        string? codeVente = null;
        var quantitePrecedente = 0;
        for (var i = 0; i < lignes.Count; i++)
        {
            var l = lignes[i];
            void Erreur(string message) => erreurs.Add($"Élément en plus {i + 1} : {message}");
            if (!codes.TryGetValue(l.CodeLigne, out var code)) { Erreur($"le code ligne « {l.CodeLigne} » n'existe pas."); continue; }
            if (l.Quantite < 0 || l.Quantite > QuantiteMaximum) Erreur("quantité hors limites.");
            if (Math.Abs(l.PrixUnitaire) > PrixMaximum) Erreur("prix unitaire hors limites.");
            if (l.TauxCommission < 0 || l.TauxCommission > TauxMaximum) Erreur("taux de commission hors limites.");
            switch (l.CodeLigne == CodeTexte ? "T" : code.Type)
            {
                case "V":
                    codeVente ??= l.CodeLigne;
                    if (l.CodeLigne != codeVente) Erreur("le code ligne de vente doit être le même sur toutes les lignes.");
                    if (l.Article == "") Erreur("l'article est obligatoire.");
                    else if (l.Article != ArticleDivers)
                    {
                        if (articles.GetValueOrDefault((l.Article, l.Indice)) is not { } a) Erreur($"l'article {l.Article} {l.Indice} n'existe pas.");
                        else if (a.Remplace) Erreur($"l'article {l.Article} {l.Indice} est remplacé.");
                        else if (a.GereEnStock) Erreur($"l'article {l.Article} {l.Indice} est géré en stock : livrez-le sur une ligne du BL.");
                        else if (l.Designation.Trim() == "") l.Designation = a.Designation;
                    }
                    if (l.Designation.Trim() == "") Erreur("la désignation est obligatoire.");
                    if (l.Unite == "") Erreur("l'unité est obligatoire.");
                    else if (!unites.Contains(l.Unite)) Erreur($"l'unité « {l.Unite} » n'existe pas.");
                    if (l.Quantite == 0 && l.Unite != "LT") l.Quantite = quantitePrecedente;
                    if (l.Quantite == 0 && l.Unite != "LT") Erreur("la quantité est obligatoire.");
                    quantitePrecedente = l.Quantite;
                    if (l.PrixUnitaire == 0) Erreur("le prix unitaire est obligatoire.");
                    break;
                case "P" or "E":
                    if (l.Article != "") Erreur("pas d'article sur une ligne de port.");
                    if (l.Quantite != 0) Erreur("pas de quantité sur une ligne de port.");
                    if (l.Unite != "") Erreur("pas d'unité sur une ligne de port.");
                    if (l.Designation.Trim() == "") l.Designation = code.Libelle;
                    if (l.PrixUnitaire == 0) Erreur("le prix unitaire est obligatoire.");
                    break;
                case "T" when l.CodeLigne != CodeTexte:
                    Erreur($"une ligne de texte prend le code ligne {CodeTexte}.");
                    break;
                case "T":
                    if (l.Article != "" || l.Quantite != 0 || l.Unite != "" || l.PrixUnitaire != 0 || l.TauxCommission != 0)
                        Erreur("une ligne de texte n'a que la désignation.");
                    break;
                default:
                    Erreur($"type de ligne « {code.Type} » non autorisé.");
                    break;
            }
        }
        return erreurs;
    }

    private static string Net(string? v) => (v ?? "").Trim();
}

using NetPrint.Noyau.Tiers;
using NetPrint.Socle;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Saisie d'une proforma (Fen_SaisieProforma : création, modification, copie). En-tête PRO200 (conditions, adresse de facturation
// figée), lignes PRO200D avec leur texte complémentaire PRO200T (19 lignes de 40 caractères), pied PRO201 (19 lignes de 40).
// Le code ligne de vente, saisi une fois, est écrit sur chaque ligne (DNCLIG) comme le WinDev. En modification, l'empreinte
// de la proforma lue à l'ouverture sert de verrou optimiste (R3 : remplace PRTLCK).
// =====================================================================
public sealed class SaisieProforma
{
    public const int LignesTexte = 19, LongueurTexte = 40, MaximumLignes = 999;

    public int Numero { get; init; }                 // 0 en création et en copie (n° attribué à l'enregistrement, R2)
    public CleTiers Tiers { get; init; }
    public string NomTiers { get; init; } = "";
    public string Langue { get; init; } = "";        // AA0003.CDOP10 / AX00F.DLANG : désignations et textes SPF021
    public DateOnly? Date { get; set; }
    public string ReferenceCommande { get; set; } = "";
    public DateOnly? DateCommande { get; set; }
    public string ModeReglement { get; set; } = "";  // AA00081 'RG'
    public int DelaiReglement { get; set; }          // CCECH, jours
    public int JourReglement { get; set; }           // CCLE, « le »
    public string CodeLigneVente { get; set; } = ""; // FAC020 LTYPE 'V' : donne la TVA (R9)
    public int? Transporteur { get; set; }           // B200F
    public string TypePort { get; set; } = "";       // incoterm (HTYPP)
    public string ObservationIncoterm { get; set; } = "";
    public string MentionReglement { get; set; } = "";
    public AdresseProforma Adresse { get; set; } = new();
    public List<LigneSaisieProforma> Lignes { get; init; } = [];
    public string Pied { get; set; } = "";           // une ligne de texte par ligne PRO201

    // Listes de la saisie
    public IReadOnlyList<(string Code, string Libelle)> ModesReglement { get; init; } = [];
    public IReadOnlyList<(string Code, string Libelle)> CodesLigneVente { get; init; } = [];
    public IReadOnlyList<UniteProforma> Unites { get; init; } = [];
    public IReadOnlyList<AdresseProforma> AdressesFacturation { get; init; } = [];   // A500F du client (ALFACT = 'O')

    // Empreinte de la proforma lue à l'ouverture en modification ; null en création et en copie
    public string? Origine { get; init; }
    public bool Modification => Origine is not null;
}

public sealed class AdresseProforma
{
    public string Libelle { get; init; } = "";       // pour la liste des adresses du client
    public string FormeJuridique { get; set; } = "";
    public string RaisonSociale { get; set; } = "";
    public string Rue1 { get; set; } = "";
    public string Rue2 { get; set; } = "";
    public string Rue3 { get; set; } = "";
    public string Rue4 { get; set; } = "";
    public string CodePostal { get; set; } = "";
    public string Ville { get; set; } = "";
    public string Pays { get; set; } = "";

    public AdresseProforma Copier() => (AdresseProforma)MemberwiseClone();
}

// Unité de prix AA00083 'UV' : diviseur TNUM (1 000 pour un prix au mille, 999 999 999 pour « Le tout »)
public sealed record UniteProforma(string Code, string Libelle, long Diviseur);

public sealed class LigneSaisieProforma
{
    public string Article { get; set; } = "";
    public string Indice { get; set; } = "";
    public string Designation { get; set; } = "";
    public int? Quantite { get; set; }
    public decimal? PrixUnitaire { get; set; }
    public string Unite { get; set; } = "";
    public bool Gratuite { get; set; }
    public string Texte { get; set; } = "";
    // Prix saisi par l'utilisateur (ou lu sur la proforma) : la cascade de tarifs ne le remplace plus (R7)
    public bool PrixSaisi { get; set; }
    public string SourcePrix { get; set; } = "";
    // Article pour lequel désignation, texte et unité ont été repris (un changement d'article les reprend)
    public string ArticleComplete { get; set; } = "";

    public string CleArticle => $"{Article.Trim().ToUpperInvariant()}|{Indice.Trim().ToUpperInvariant()}";
    public LigneSaisieProforma Copier() => (LigneSaisieProforma)MemberwiseClone();
}

public static class ReglesProforma
{
    // R8 : valeur = quantité / diviseur de l'unité × PU (arrondie au centime, comme la commande) ; gratuite ou unité inconnue : 0
    public static decimal Montant(LigneSaisieProforma l, IReadOnlyList<UniteProforma> unites) =>
        l.Gratuite || unites.FirstOrDefault(u => u.Code == l.Unite) is not { } u ? 0
            : MoteurPrixCommande.Montant(l.PrixUnitaire ?? 0, l.Quantite ?? 0, u.Diviseur);

    public static decimal MontantHt(SaisieProforma s) => s.Lignes.Sum(l => Montant(l, s.Unites));

    // Lignes d'un texte, sans les lignes blanches de fin (R12)
    public static IReadOnlyList<string> Lignes(string texte)
    {
        var lignes = texte.Replace("\r", "").Split('\n').Select(x => x.TrimEnd()).ToList();
        while (lignes.Count > 0 && lignes[^1] == "") lignes.RemoveAt(lignes.Count - 1);
        return lignes;
    }

    // Controle_Entete et Controle_Grille (R1, R5, R6, R8, R9) et tailles des colonnes PRO200 / PRO200D / PRO200T / PRO201
    public static void Controler(SaisieProforma s)
    {
        static string T(string x) => x.Trim();
        (s.ReferenceCommande, s.ModeReglement, s.CodeLigneVente, s.TypePort, s.ObservationIncoterm, s.MentionReglement) =
            (T(s.ReferenceCommande), T(s.ModeReglement), T(s.CodeLigneVente).ToUpperInvariant(), T(s.TypePort).ToUpperInvariant(),
             T(s.ObservationIncoterm), T(s.MentionReglement).ToUpperInvariant());
        var a = s.Adresse;
        (a.FormeJuridique, a.RaisonSociale, a.Rue1, a.Rue2, a.Rue3, a.Rue4, a.CodePostal, a.Ville, a.Pays) =
            (T(a.FormeJuridique), T(a.RaisonSociale), T(a.Rue1), T(a.Rue2), T(a.Rue3), T(a.Rue4), T(a.CodePostal), T(a.Ville), T(a.Pays).ToUpperInvariant());

        if (s.Date is null) throw new RegleMetierException("La date de la proforma doit être renseignée.");
        if (s.CodeLigneVente == "") throw new RegleMetierException("Le code ligne vente doit être renseigné.");
        if (s.ModeReglement == "") throw new RegleMetierException("Le mode de règlement doit être renseigné.");
        if (a.RaisonSociale == "") throw new RegleMetierException("La raison sociale doit être renseignée.");
        if (a.Rue1 == "") throw new RegleMetierException("La rue doit être renseignée.");
        if (a.Ville == "") throw new RegleMetierException("La ville doit être renseignée.");
        if (s.DelaiReglement is < 0 or > 999 || s.JourReglement is < 0 or > 99) throw new RegleMetierException("Le délai de règlement est incorrect.");
        if (s.Transporteur is < 0 or > 99) throw new RegleMetierException("Le transporteur n'existe pas.");
        foreach (var (texte, longueur, libelle) in new[]
                 {
                     (s.ReferenceCommande, 15, "La référence de commande"), (s.TypePort, 3, "Le type de port"),
                     (s.ObservationIncoterm, 30, "L'observation incoterm"), (s.MentionReglement, 1, "La mention de règlement"),
                     (a.FormeJuridique, 4, "La forme juridique"), (a.RaisonSociale, 34, "La raison sociale"), (a.Rue1, 38, "La rue"),
                     (a.Rue2, 38, "La rue (2)"), (a.Rue3, 38, "La rue (3)"), (a.Rue4, 38, "La rue (4)"), (a.CodePostal, 10, "Le code postal"),
                     (a.Ville, 38, "La ville"), (a.Pays, 3, "Le code pays"),
                 })
            if (texte.Length > longueur) throw new RegleMetierException($"{libelle} ne peut dépasser {longueur} caractères.");
        ControlerTexte(Lignes(s.Pied), "Le texte de pied");

        if (s.Lignes.Count == 0) throw new RegleMetierException("Au moins une ligne doit être saisie.");
        if (s.Lignes.Count > SaisieProforma.MaximumLignes) throw new RegleMetierException($"Une proforma ne peut compter plus de {SaisieProforma.MaximumLignes} lignes.");
        for (var i = 0; i < s.Lignes.Count; i++)
        {
            var l = s.Lignes[i];
            void Erreur(string message) => throw new RegleMetierException($"Ligne {i + 1} : {message}");
            (l.Article, l.Indice, l.Designation, l.Unite) = (T(l.Article).ToUpperInvariant(), T(l.Indice).ToUpperInvariant(), T(l.Designation), T(l.Unite));
            if (l.Article == "") Erreur("renseignez l'article ou supprimez la ligne.");
            if (l.Article.Length > 15 || l.Indice.Length > 2) Erreur("le code article est trop long (15 caractères, indice 2).");
            if (l.Designation == "") Erreur("la désignation est obligatoire.");
            if (l.Designation.Length > 40) Erreur("la désignation ne peut dépasser 40 caractères.");
            if (l.Quantite is null or 0) Erreur("la quantité est obligatoire.");
            if (l.Quantite is < 0 or > 99_999_999) Erreur("la quantité doit être comprise entre 1 et 99 999 999.");
            if (!l.Gratuite && l.PrixUnitaire is null or 0) Erreur("le prix est obligatoire.");
            if (l.Gratuite && l.PrixUnitaire is not (null or 0)) Erreur("le prix unitaire ne peut être différent de 0 si l'article est gratuit.");
            if (l.PrixUnitaire is { } pu && (pu < 0 || pu > 9_999_999.99m || decimal.Round(pu, 2) != pu))
                Erreur("le prix doit être compris entre 0 et 9 999 999,99 avec deux décimales au plus.");
            if (l.Unite == "") Erreur("l'unité de prix est obligatoire.");
            if (s.Unites.All(u => u.Code != l.Unite)) Erreur($"l'unité {l.Unite} n'existe pas.");
            if (Math.Abs(Montant(l, s.Unites)) > 9_999_999.99m) Erreur("le montant dépasse 9 999 999,99.");
            ControlerTexte(Lignes(l.Texte), $"Ligne {i + 1} : le texte complémentaire");
        }
    }

    private static void ControlerTexte(IReadOnlyList<string> lignes, string libelle)
    {
        if (lignes.Count > SaisieProforma.LignesTexte)
            throw new RegleMetierException($"{libelle} ne peut dépasser {SaisieProforma.LignesTexte} lignes.");
        if (lignes.Any(x => x.Length > SaisieProforma.LongueurTexte))
            throw new RegleMetierException($"{libelle} ne peut dépasser {SaisieProforma.LongueurTexte} caractères par ligne.");
    }
}

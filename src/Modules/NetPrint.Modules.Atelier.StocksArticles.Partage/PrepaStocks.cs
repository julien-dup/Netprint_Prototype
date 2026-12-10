namespace NetPrint.Modules.Atelier.StocksArticles.Partage;

// Sortie de stock - Prépa de StocksArticles (fonction 3, lot SA4 ; FEN_SortieStockPrepa1 à 4, getOpr, getQuantitesStockArticle,
// controleSSCC PREP, generePrepa)

// OPR (OPR010) et ses lignes non livrées (OPR015) ; client, date prévue et adresse de livraison : ceux de la 1re ligne (terminal)
public sealed record OprStocks(
    int Numero, string Client, string DatePrevue, string LivraisonNom, string LivraisonRue1, string LivraisonRue2,
    string LivraisonCodePostal, string LivraisonVille, string Commentaires, IReadOnlyList<LigneOprStocks> Lignes);

// Ligne d'OPR : stock de l'article hors dépôts surplus (AK00F), en cours de fabrication au dépôt principal, OF affectés à la
// commande (AB0020 : lots n° + clé), texte de la ligne (OPR016)
public sealed record LigneOprStocks(
    int Ligne, string Article, string Indice, string RefImprime, string Designation, string DatePrevue, decimal QuantiteAPreparer,
    decimal QuantitePreparee, decimal QuantiteEnStock, decimal QuantiteEnCoursFab, string Texte, int Commande, string CleCommande,
    IReadOnlyList<string> Lots);

// Stock de l'article par lot et emplacement (AP00F, hors dépôts surplus), plus le total des dépôts surplus (« SURPLUS »)
public sealed record StockArticleStocks(string Lot, string Emplacement, decimal Quantite);

// Écran 3 : unités scannées pour la ligne d'OPR (controleSSCC PREP)
public sealed record ControlePrepa(int Opr, int Ligne, IReadOnlyList<string> Sscc);

// Écran 4 : préparation demandée (generePrepa)
public sealed record PrepaStocks(int Opr, int Ligne, IReadOnlyList<string> Sscc);

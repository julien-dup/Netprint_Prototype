namespace NetPrint.Modules.Atelier.Partage;

// Unités de PROD_ENTITE vues par la tablette, communes aux versions (lot T2 de PPG, remontées au socle au lot SA1)

// Unités d'un ou plusieurs emplacements (saisie = début du code) ; Limite : liste coupée (saisie trop courte)
public sealed record ContenuEmplacement(string Emplacement, IReadOnlyList<UniteAtelier> Unites, bool Limite);

public sealed record FicheUnite(bool PaletteGroupee, string DateGroupage, IReadOnlyList<UniteAtelier> Unites);

// Unité (PROD_ENTITE) et ce qui l'entoure : article (SPF010), OF et client (AB001, AA0003), dépôt (B100F), colis
// (PROD_COLISAGE), BL (EXP009), OPR (OPR015). Champs de GRAGetEntite, dates déjà mises en forme.
public sealed record UniteAtelier(
    string Sscc, string Statut, string RefImprime, string Designation, string Article, string Indice, string Client,
    int NumeroOf, string CleOf, string DesignationDossier1, string DesignationDossier2, decimal Quantite, string DateFabrication,
    int Depot, string NomDepot, string Emplacement, string OperateurFabrication, string OperateurMiseEnStock,
    string OperateurPrepa, int NumeroColisage, string OperateurColisage, int NumeroOpr, int NumeroCommande,
    string CleCommande, int NumeroBl, string DateBl, string BlRetour, string PaletteGroupee, string DateEntreeStockLog,
    string DateSortieStockLog, string SsccRetour, string ConditionnementFinal, string SsccOrigine)
{
    public bool EstPaletteGroupee => Sscc.StartsWith('G');

    // Libellés des statuts PROD_ENTITE (controleStatutsSSCC du PHP)
    public string LibelleStatut => Statut switch
    {
        "0" => "déclarée",
        "1" => "fabriquée",
        "2" => "en stock",
        "3" => "en prépa",
        "4" => "conditionnée",
        "5" => "expédiée",
        "6" => "sortie ou détruite",
        "7" => "retournée",
        _ => $"statut {Statut}",
    };
}

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Modification d'un produit (FEN_SaisieProduit, traitement 2), partie commerciale : zones saisies et valeurs lues à l'ouverture
// (Origine), qui servent de verrou optimiste (R15 : remplace PRTLCK). Les éléments de fabrication relèvent de Production.
// =====================================================================
public sealed class ModificationProduit
{
    public int Numero { get; init; }
    public int? CompteGeneral { get; set; }
    public int? CompteClient { get; set; }
    public string Categorie { get; set; } = "";
    public string SousCategorie { get; set; } = "";
    public string Designation1 { get; set; } = "";
    public string Designation2 { get; set; } = "";
    public decimal LargeurFini { get; set; }
    public decimal HauteurFini { get; set; }
    public decimal TroisiemeCote { get; set; }
    public decimal LargeurOuvert { get; set; }
    public decimal HauteurOuvert { get; set; }
    public string Unite { get; set; } = "M";           // M millimètres, P pouces
    public int CahiersFeuillets { get; set; }
    public int ExemplairesLiasse { get; set; }
    public string SensEnroulement { get; set; } = "";  // AA00081 'LS', 1 à 8 ; blanc = au choix (R18)
    public int? Devis { get; set; }
    public int Version { get; set; }
    public int Hypothese { get; set; }
    public string FicheSpecification { get; set; } = "";
    public DateOnly? SpecificationEnvoyee { get; set; }
    public DateOnly? SpecificationValidee { get; set; }
    public string CommentaireSpecification { get; set; } = "";
    public string ModeleEtiquette { get; set; } = "";
    public string Fabricant { get; set; } = "";

    public IReadOnlyDictionary<string, object?> Origine { get; init; } = new Dictionary<string, object?>();
}

// Droits des produits (R16) pour griser les boutons, lus par le service unique IDroits (DroitsVentesCatalogue) :
// modification (dont tarifs et réactivation) et clôture. L'option Création de MOD500 n'a jamais servi : elle n'est pas reprise.
public sealed record DroitsProduit(bool Modification, bool Cloture);

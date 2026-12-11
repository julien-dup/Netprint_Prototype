namespace NetPrint.Modules.Atelier.ProduitsFinis.Partage;

// Adresses de la version « Produits finis » (PPG) de la tablette : menu et fonctions. Les adresses communes à toutes les
// versions (connexion, API, choix de l'application) sont dans AdressesAtelier (socle). Les @page des écrans reprennent ces
// valeurs en dur (un @page ne lit pas une constante).
public static class AdressesProduitsFinis
{
    // Menu « Produits finis » (WebAssembly) et ses fonctions
    public const string Menu = "/atelier/produits-finis";
    public const string DeclarationFabrication = "/atelier/produits-finis/declaration";
    public const string InformationsUnite = "/atelier/produits-finis/unite";
    public const string ConsultationReference = "/atelier/produits-finis/reference";
    public const string ConsultationEmplacement = "/atelier/produits-finis/emplacement";
    public const string EnvoiKimmel = "/atelier/produits-finis/envoi";
    public const string ReceptionKimmel = "/atelier/produits-finis/reception";
    public const string Stockage = "/atelier/produits-finis/stockage";
    public const string Prepa = "/atelier/produits-finis/prebl";
    public const string PickingPrepa = "/atelier/produits-finis/picking";
    public const string Chargement = "/atelier/produits-finis/chargement";
    public const string FusionPalettes = "/atelier/produits-finis/fusion";
    public const string Groupage = "/atelier/produits-finis/groupage";
    public const string RangementKimmel = "/atelier/produits-finis/rangement";
    public const string TransfertDepot = "/atelier/produits-finis/transfert-depot";
    public const string EntreeSimple = "/atelier/produits-finis/entree-simple";

    // Écrans propres à la version CFP (conception § 6.5 : /atelier/<famille>/<version>/…)
    public const string PrepaCfp = "/atelier/produits-finis/cfp/prebl";
    public const string PickingCfp = "/atelier/produits-finis/cfp/picking";
}

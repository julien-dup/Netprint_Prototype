namespace NetPrint.Modules.Atelier.ProduitsFinis.Partage;

// Adresses de la tablette d'atelier, une seule source pour le serveur, le client WebAssembly et la règle d'isolation du poste
// d'atelier (RestrictionAtelier de NetPrint.Web). Les @page des écrans reprennent ces valeurs en dur (un @page ne lit pas
// une constante).
public static class AdressesAtelier
{
    // Lien donné au client pour ses tablettes : « /atelier?societe=8 » (redirigé vers la connexion ou le menu)
    public const string Atelier = "/atelier";

    // Connexion de l'opérateur (page statique de NetPrint.Web) et ses formulaires postés
    public const string ConnexionAtelier = "/atelier/connexion";
    public const string CompteAtelier = "/compte/atelier";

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

    // API du module, appelée par les écrans de la tablette
    public const string Api = "/api/atelier";
    public const string Session = Api + "/session";

    // Seules adresses servies à une session d'atelier (avec les fichiers du client et de la charte : PosteAtelier du Socle)
    public static readonly IReadOnlyList<string> PrefixesAtelier = [Atelier, Api, CompteAtelier];
}

namespace NetPrint.Modules.Atelier.Partage;

// Adresses communes à toutes les versions de la tablette d'atelier, une seule source pour le serveur, le client WebAssembly
// et la règle d'isolation du poste d'atelier (RestrictionAtelier de NetPrint.Web). Les adresses du menu et des fonctions
// d'une version sont dans sa famille (AdressesProduitsFinis…).
public static class AdressesAtelier
{
    // Lien donné au client pour ses tablettes : « /atelier?societe=8 » (redirigé vers la connexion, le choix de
    // l'application ou le menu de la version)
    public const string Atelier = "/atelier";

    // Connexion de l'opérateur (page statique de NetPrint.Web) et ses formulaires postés
    public const string ConnexionAtelier = "/atelier/connexion";
    public const string CompteAtelier = "/compte/atelier";

    // Choix de l'application quand la société en a plusieurs (écran WebAssembly) et formulaire posté du choix
    public const string Choix = "/atelier/choix";
    public const string ChoixVersion = CompteAtelier + "/version";

    // API de la tablette (socle et familles), appelée par les écrans
    public const string Api = "/api/atelier";
    public const string Session = Api + "/session";

    // Fonctions communes aux versions (socle) : consultation d'une référence, image d'un article (SPF019)
    public const string Reference = Api + "/reference";
    public const string ImageArticle = Api + "/article/image";
    public const string Depots = Api + "/stock/depots";
    public const string ArticlesOf = Api + "/stock/of";
    public const string Emplacement = Api + "/stock/emplacement";

    // Seules adresses servies à une session d'atelier (avec les fichiers du client et de la charte : PosteAtelier du Socle) ;
    // elles couvrent les écrans et l'API de toutes les familles
    public static readonly IReadOnlyList<string> PrefixesAtelier = [Atelier, Api, CompteAtelier];
}
